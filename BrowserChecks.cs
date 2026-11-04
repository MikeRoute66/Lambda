using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

// Optional Windows browser integration check. Uses installed Edge, not NuGet/Node.
static class BrowserChecks
{
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
    static readonly CancellationTokenSource Timeout = new CancellationTokenSource(90000);
    static int sequence;
    static Dictionary<string, object> Command(ClientWebSocket socket, string method, object parameters)
    {
        int id = ++sequence;
        byte[] message = Encoding.UTF8.GetBytes(Json.Serialize(new { id = id, method = method, @params = parameters }));
        socket.SendAsync(new ArraySegment<byte>(message), WebSocketMessageType.Text, true, Timeout.Token).GetAwaiter().GetResult();
        while (true)
        {
            using (var output = new MemoryStream())
            {
                var buffer = new byte[65536]; WebSocketReceiveResult received;
                do
                {
                    received = socket.ReceiveAsync(new ArraySegment<byte>(buffer), Timeout.Token).GetAwaiter().GetResult();
                    if (received.MessageType == WebSocketMessageType.Close) throw new Exception("Browser closed unexpectedly.");
                    output.Write(buffer, 0, received.Count);
                } while (!received.EndOfMessage);
                var reply = Json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(output.ToArray()));
                if (!reply.ContainsKey("id") || Convert.ToInt32(reply["id"]) != id) continue;
                if (reply.ContainsKey("error")) throw new Exception(Json.Serialize(reply["error"]));
                return (Dictionary<string, object>)reply["result"];
            }
        }
    }
    static string Get(string url) { using (var web = new WebClient()) return web.DownloadString(url); }
    static int Main()
    {
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string artifacts = Path.Combine(root, ".browser-qa"); Directory.CreateDirectory(artifacts);
        Process server = null, browser = null;
        try
        {
            string savedData = Path.Combine(artifacts, "saved-" + Guid.NewGuid().ToString("N"));
            var serverInfo = new ProcessStartInfo(Path.Combine(root, "LambdaDiagrams.exe"), "15082 --no-browser --data-directory=\"" + savedData + "\"") { UseShellExecute = false, CreateNoWindow = true };
            server = Process.Start(serverInfo);
            string edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
            browser = Process.Start(new ProcessStartInfo(edge, "--headless --disable-gpu --no-first-run --no-default-browser-check --remote-debugging-port=19282 --window-size=1440,1100 --user-data-dir=\"" + Path.Combine(artifacts, "profile") + "\" http://localhost:15082") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
            string endpoint = null;
            for (int attempt = 0; attempt < 100 && endpoint == null; attempt++)
            {
                try
                {
                    var pages = Json.Deserialize<List<Dictionary<string, object>>>(Get("http://localhost:19282/json"));
                    foreach (var page in pages) if ((string)page["type"] == "page" && ((string)page["url"]).StartsWith("http://localhost:15082")) endpoint = (string)page["webSocketDebuggerUrl"];
                }
                catch (WebException) { }
                Thread.Sleep(100);
            }
            if (endpoint == null) throw new Exception("Browser debugging endpoint did not start.");
            using (var socket = new ClientWebSocket())
            {
                socket.ConnectAsync(new Uri(endpoint), Timeout.Token).GetAwaiter().GetResult();
                string script = @"(async () => {
                  const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
                  const until = async (test, name) => { for(let i=0;i<150;i++){ if(test()) return; await sleep(50); } throw new Error(name); };
                  const check = (ok, name) => { if(!ok) throw new Error(name); };
                  await until(() => document.getElementById('draw') && !document.getElementById('draw').disabled && document.querySelector('#diagram-stage svg'), 'Initial page did not render');
                  const input = document.getElementById('expression');
                  input.value = '(λx.x x) (λz.z)'; input.dispatchEvent(new Event('input', { bubbles: true }));
                  document.getElementById('playback-speed').value = '1500';
                  document.getElementById('evaluate').click();
                  await until(() => document.querySelector('.substitution-copy'), 'No moving argument copies appeared');
                  const moving = document.querySelector('.substitution-copy');
                  const positions = () => [moving.getAttribute('x1'), moving.getAttribute('y1'), moving.getAttribute('x2'), moving.getAttribute('y2')].join(',');
                  const before = positions(); await sleep(130);
                  check(before !== positions(), 'Argument geometry did not move across the diagram');
                  check(document.querySelectorAll('.substitution-trail').length === 2, 'Duplicated argument must have two flight paths');
                  document.getElementById('pause').click(); await sleep(80);
                  const paused = positions(); await sleep(180);
                  check(paused === positions(), 'Pause did not freeze motion');
                  document.getElementById('next-step').click();
                  await until(() => document.getElementById('step-number').value === 'STEP 1', 'Single step did not finish exactly one reduction');
                  await sleep(250);
                  check(document.getElementById('step-number').value === 'STEP 1', 'Single step advanced past one reduction');
                  document.getElementById('pause').click();
                  await until(() => document.getElementById('view-state').textContent === 'COMPLETE', 'Playback did not complete');
                  check(!document.getElementById('export').disabled, 'Completed diagram could not be exported');
                  input.value = '(λx.x x) (λz.z)'; input.dispatchEvent(new Event('input', { bubbles: true }));
                  document.getElementById('evaluate').click();
                  await until(() => document.querySelector('.substitution-copy'), 'Second motion did not start');
                  document.getElementById('stop').click();
                  await until(() => document.getElementById('view-state').textContent === 'STOPPED', 'Stop did not cancel motion');
                  check(!document.querySelector('.substitution-copy'), 'Stop left transient copies in the diagram');
                  check(document.getElementById('export').disabled, 'Cancelled motion was exported as final');
                  document.querySelector('[data-preset=add]').click();
                  await until(() => document.getElementById('view-state').textContent === 'RENDERED', 'Preset failed after cancellation');
                  document.getElementById('playback-speed').value = '200';
                  document.getElementById('evaluate').click();
                  await until(() => document.getElementById('view-state').textContent === 'COMPLETE', 'Arithmetic animation did not finish');
                  check(document.getElementById('numeric-result').textContent === 'INTEGER RESULT: 5', 'Animated addition result was wrong');
                  check(document.getElementById('result-heading').textContent.includes('BETA REDUCTIONS') && !document.getElementById('result-heading').textContent.includes('ARITHMETIC'), 'Arithmetic must use beta reductions only');
                  document.querySelector('[data-preset=operatorMultiply]').click();
                  await until(() => document.getElementById('view-state').textContent === 'RENDERED', 'Operator preset failed');
                  check(document.querySelectorAll('#diagram-stage text').length === 0, 'Multiplication was rendered as an opaque label');
                  check(document.querySelectorAll('#diagram-stage line').length > 5, 'Multiplication did not expand to a lambda diagram');
                  document.querySelector('[data-preset=higher]').click();
                  await until(() => document.getElementById('view-state').textContent === 'RENDERED', 'Higher-order preset failed');
                  check(input.value === '+ * *', 'Higher-order example must use prefix symbols');
                  document.getElementById('evaluate').click();
                  await until(() => document.getElementById('view-state').textContent === 'COMPLETE', 'Adding multiplication to itself failed');
                  check(document.getElementById('numeric-result').textContent.startsWith('FUNCTION RESULT'), 'Higher-order result was not identified as a function');
                  check(document.getElementById('normal-form').textContent.includes('λ'), 'Higher-order lambda result was not displayed');
                  check(document.querySelectorAll('#diagram-stage text').length === 0, 'Higher-order result contains opaque symbols');
                  document.querySelector('[data-preset=square]').click();
                  await until(() => document.getElementById('view-state').textContent === 'RENDERED', 'Mixed lambda/math preset failed');
                  document.getElementById('evaluate').click();
                  await until(() => document.getElementById('view-state').textContent === 'COMPLETE', 'Mixed lambda/math evaluation failed');
                  check(document.getElementById('numeric-result').textContent === 'INTEGER RESULT: 25', 'Mixed lambda/math result was wrong');
                  check(document.getElementById('result-heading').textContent.includes('BETA REDUCTIONS'), 'Multiplication must use beta reductions');
                  check(!document.getElementById('copy-result').disabled, 'Final result copy button is disabled');
                  Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async text => { window.__copiedResult = text; } } });
                  const expectedCopy = document.getElementById('normal-form').textContent;
                  document.getElementById('copy-result').click();
                  await until(() => window.__copiedResult === expectedCopy, 'Copy did not write the exact final lambda term');
                  const zoom = document.getElementById('zoom-value'); zoom.value = '5'; zoom.dispatchEvent(new Event('change'));
                  check(Number(zoom.value) === 5, 'Custom zoom was clamped at ten percent');
                  document.getElementById('zoom-out').click(); check(Number(zoom.value) === 4, 'Zoom out cannot continue below ten percent');
                  document.getElementById('expression-name').value = '_qaFinal';
                  document.getElementById('save-source').value = 'result';
                  document.getElementById('save-expression-form').dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
                  await until(() => document.getElementById('saved-status').textContent.startsWith('Saved _qaFinal.'), 'Saving final result failed');
                  input.value = 'λx.* x x'; input.dispatchEvent(new Event('input', { bubbles: true }));
                  check(document.getElementById('copy-result').disabled, 'Stale final result remained copyable');
                  document.getElementById('expression-name').value = '_qaSquare';
                  document.getElementById('save-source').value = 'input';
                  document.getElementById('save-expression-form').dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
                  await until(() => document.getElementById('saved-status').textContent.startsWith('Saved _qaSquare.'), 'Saving input expression failed');
                  input.value = '_qaSquare 5'; input.dispatchEvent(new Event('input', { bubbles: true }));
                  document.getElementById('evaluate').click();
                  await until(() => document.getElementById('view-state').textContent === 'COMPLETE', 'Custom word evaluation did not complete');
                  check(document.getElementById('numeric-result').textContent === 'INTEGER RESULT: 25', 'Custom word did not expand to the saved function');
                  return 'PASS: beta motion, prefix arithmetic, copy result, zoom below 10%, saving inputs and final results, evaluating custom words';
                })()";
                var evaluated = Command(socket, "Runtime.evaluate", new { expression = script, awaitPromise = true, returnByValue = true });
                if (evaluated.ContainsKey("exceptionDetails")) throw new Exception(Json.Serialize(evaluated["exceptionDetails"]));
                Console.WriteLine(((Dictionary<string, object>)evaluated["result"])["value"]);
                Command(socket, "Page.reload", new { });
                string persistence = @"(async () => {
                  const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
                  for (let i=0;i<150;i++) {
                    const names = [...document.querySelectorAll('.saved-load')].map(button => button.textContent);
                    if (names.includes('_qaSquare') && names.includes('_qaFinal')) return 'PASS: saved expressions survive page reload';
                    await sleep(50);
                  }
                  throw new Error('Saved expressions disappeared on reload');
                })()";
                evaluated = Command(socket, "Runtime.evaluate", new { expression = persistence, awaitPromise = true, returnByValue = true });
                if (evaluated.ContainsKey("exceptionDetails")) throw new Exception(Json.Serialize(evaluated["exceptionDetails"]));
                Console.WriteLine(((Dictionary<string, object>)evaluated["result"])["value"]);
                var screenshot = Command(socket, "Page.captureScreenshot", new { format = "png" });
                File.WriteAllBytes(Path.Combine(artifacts, "animated-result.png"), Convert.FromBase64String((string)screenshot["data"]));
                // Browser.close may disconnect before sending its acknowledgement.
                try { Command(socket, "Browser.close", new { }); } catch (Exception) { }
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        finally
        {
            if (browser != null && !browser.HasExited) browser.Kill();
            if (server != null && !server.HasExited) server.Kill();
        }
    }
}
