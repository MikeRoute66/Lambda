using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LambdaDiagrams
{
    // Loopback-only HTTP host; no framework packages or administrator URL reservations.
    static class Program
    {
        static readonly string Root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot");
        static TcpListener listener;
        static ExpressionStore expressions;
        static volatile bool closing;
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int MessageBox(IntPtr window, string text, string caption, uint type);
        static void StartupError(string message, bool interactive)
        {
            Console.Error.WriteLine(message);
            if (interactive && Environment.OSVersion.Platform == PlatformID.Win32NT)
                MessageBox(IntPtr.Zero, message, "Lambda Diagrams", 0x10);
        }
        static int Main(string[] args)
        {
            int port = 5080;
            string dataDirectory = null;
            bool openBrowser = true, hasPort = false;
            foreach (string arg in args)
            {
                if (arg == "--no-browser") { openBrowser = false; continue; }
                if (arg.StartsWith("--data-directory=")) { dataDirectory = arg.Substring("--data-directory=".Length); continue; }
                if (hasPort || !int.TryParse(arg, out port) || port < 1024 || port > 65535)
                { Console.Error.WriteLine("Usage: LambdaDiagrams.exe [port: 1024-65535] [--no-browser] [--data-directory=path]"); return 1; }
                hasPort = true;
            }
            try
            {
                string data = dataDirectory ?? Environment.GetEnvironmentVariable("LAMBDA_DATA_DIRECTORY");
                expressions = new ExpressionStore(Path.Combine(string.IsNullOrEmpty(data) ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data") : data, "expressions.xml"));
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is FormatException || ex is System.Xml.XmlException || ex is ArgumentException)) throw;
                StartupError("Could not load saved expressions: " + ex.Message, openBrowser); return 1;
            }
            listener = new TcpListener(IPAddress.Loopback, port);
            try { listener.Start(); }
            catch (SocketException ex) { StartupError("Could not start the app: " + ex.Message, openBrowser); return 1; }
            Console.WriteLine("Lambda Diagrams: http://localhost:" + port + " — press Ctrl+C to stop.");
            if (openBrowser)
            {
                // Start accepting before launching, so the first browser request is ready.
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { Process.Start(new ProcessStartInfo("http://localhost:" + port) { UseShellExecute = true }); }
                    catch (Win32Exception ex) { StartupError("Open http://localhost:" + port + " in your browser. " + ex.Message, true); }
                    catch (InvalidOperationException ex) { StartupError("Open http://localhost:" + port + " in your browser. " + ex.Message, true); }
                });
            }
            while (!closing)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate { Handle(client, port); });
                }
                catch (SocketException) { if (!closing) throw; }
                catch (InvalidOperationException) { if (!closing) throw; }
            }
            return 0;
        }
        static string ReadLine(Stream stream)
        {
            var bytes = new List<byte>(); int b;
            while ((b = stream.ReadByte()) != -1)
            {
                if (b == 10) return Encoding.ASCII.GetString(bytes.ToArray()).TrimEnd('\r');
                if (bytes.Count >= 8192) throw new IOException("Header too long.");
                bytes.Add((byte)b);
            }
            throw new IOException("Incomplete request.");
        }
        static void Reply(Stream stream, int code, string type, byte[] body)
        {
            Headers(stream, code, type, body.Length);
            stream.Write(body, 0, body.Length);
        }
        static void Headers(Stream stream, int code, string type, int? length)
        {
            string status = code == 200 ? "OK" : code == 400 ? "Bad Request" : code == 404 ? "Not Found" : code == 413 ? "Payload Too Large" : code == 500 ? "Internal Server Error" : "Forbidden";
            byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "; charset=utf-8\r\n" + (length.HasValue ? "Content-Length: " + length.Value + "\r\n" : "") + "Connection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self'; img-src 'self' blob:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'\r\n\r\n");
            stream.Write(header, 0, header.Length);
        }
        static string Frame(Evaluation result, string kind)
        {
            string motion = "null";
            if (result.Motion != null)
            {
                var targets = new List<string>();
                foreach (string path in result.Motion.Targets) targets.Add(Json(path));
                motion = "{\"redex\":" + Json(result.Motion.Redex) + ",\"parameter\":" + Json(result.Motion.Parameter) + ",\"kind\":" + Json(result.Motion.Kind) + ",\"description\":" + Json(result.Motion.Description) + ",\"targets\":[" + string.Join(",", targets.ToArray()) + "]}";
            }
            return "{\"type\":" + Json(kind) + ",\"svg\":" + Json(Diagram.Create(result.Term).Svg()) + ",\"expression\":" + Json(result.Expression) + ",\"value\":" + Json(result.Value) + ",\"steps\":" + result.Steps + ",\"betaSteps\":" + result.BetaSteps + ",\"mathSteps\":" + result.MathSteps + ",\"motion\":" + motion + "}";
        }
        static void StreamEvaluation(NetworkStream stream, Term term)
        {
            Headers(stream, 200, "application/x-ndjson", null);
            int bytes = 0;
            Action<string> send = delegate(string json)
            {
                byte[] data = Encoding.UTF8.GetBytes(json + "\n");
                stream.Write(data, 0, data.Length); stream.Flush(); bytes += data.Length;
            };
            try
            {
                Evaluation result = Interpreter.Evaluate(term, delegate(Evaluation frame)
                {
                    string json = Frame(frame, "step");
                    if (bytes + Encoding.UTF8.GetByteCount(json) > 16 * 1024 * 1024)
                        throw new FormatException("Animation reached the 16 MB trace limit. Try a smaller expression.");
                    send(json);
                });
                send("{\"type\":\"complete\",\"value\":" + Json(result.Value) + ",\"steps\":" + result.Steps + ",\"betaSteps\":" + result.BetaSteps + ",\"mathSteps\":" + result.MathSteps + "}");
            }
            catch (FormatException ex) { send("{\"type\":\"error\",\"message\":" + Json(ex.Message) + "}"); }
        }
        static void Text(Stream stream, int code, string message) { Reply(stream, code, "text/plain", Encoding.UTF8.GetBytes(message)); }
        static void SavedExpressions(Stream stream)
        {
            var snapshot = expressions.Snapshot(); var names = new List<string>(snapshot.Keys); names.Sort(StringComparer.Ordinal);
            var rows = new List<string>();
            foreach (string name in names) rows.Add("{\"name\":" + Json(name) + ",\"expression\":" + Json(snapshot[name]) + "}");
            Reply(stream, 200, "application/json", Encoding.UTF8.GetBytes("[" + string.Join(",", rows.ToArray()) + "]"));
        }
        static Dictionary<string, string> Form(byte[] body)
        {
            var result = new Dictionary<string, string>();
            foreach (string part in Encoding.UTF8.GetString(body).Split('&'))
            {
                int split = part.IndexOf('='); if (split < 0) throw new FormatException("Invalid saved-expression request.");
                try
                {
                    string key = Uri.UnescapeDataString(part.Substring(0, split).Replace("+", " "));
                    string value = Uri.UnescapeDataString(part.Substring(split + 1).Replace("+", " "));
                    if (result.ContainsKey(key)) throw new FormatException("Duplicate form field."); result.Add(key, value);
                }
                catch (UriFormatException) { throw new FormatException("Invalid form encoding."); }
            }
            return result;
        }
        static string Json(string value)
        {
            if (value == null) return "null";
            var result = new StringBuilder("\"");
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') result.Append('\\').Append(c);
                else if (c < 32) result.Append("\\u").Append(((int)c).ToString("x4"));
                else result.Append(c);
            }
            return result.Append('"').ToString();
        }
        static void Handle(TcpClient client, int port)
        {
            using (client)
            {
                client.ReceiveTimeout = 5000; client.SendTimeout = 5000;
                try
                {
                    using (NetworkStream stream = client.GetStream())
                    {
                        string[] request = ReadLine(stream).Split(' ');
                        if (request.Length != 3) { Text(stream, 400, "Invalid request."); return; }
                        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        for (int n = 0; ; n++)
                        {
                            string line = ReadLine(stream); if (line.Length == 0) break;
                            int colon = line.IndexOf(':');
                            if (n >= 50 || colon <= 0 || headers.ContainsKey(line.Substring(0, colon))) { Text(stream, 400, "Invalid headers."); return; }
                            headers.Add(line.Substring(0, colon), line.Substring(colon + 1).Trim());
                        }
                        string host;
                        if (!headers.TryGetValue("Host", out host) || (host != "localhost:" + port && host != "127.0.0.1:" + port)) { Text(stream, 403, "Use the local application URL."); return; }
                        string origin;
                        bool foreignOrigin = headers.TryGetValue("Origin", out origin) && origin != "http://" + host;
                        if (request[0] == "POST" && (request[1] == "/api/diagram" || request[1] == "/api/evaluate" || request[1] == "/api/evaluate/stream" || request[1] == "/api/shutdown" || request[1] == "/api/expressions" || request[1] == "/api/expressions/delete"))
                        {
                            string size; int length;
                            if (headers.ContainsKey("Transfer-Encoding") || !headers.TryGetValue("Content-Length", out size) || !int.TryParse(size, out length) || length < 0) { Text(stream, 400, "Content-Length is required."); return; }
                            if (length > (request[1].StartsWith("/api/expressions") ? 12000000 : 4000000)) { Text(stream, 413, "Expression is too large."); return; }
                            byte[] body = new byte[length]; int read = 0;
                            while (read < length) { int n = stream.Read(body, read, length - read); if (n == 0) throw new IOException(); read += n; }
                            if (foreignOrigin) { Text(stream, 403, "Cross-origin requests are not allowed."); return; }
                            if (request[1] == "/api/shutdown")
                            {
                                Text(stream, 200, "App closed. You can close this tab.");
                                closing = true; listener.Stop(); return;
                            }
                            try
                            {
                                if (request[1].StartsWith("/api/expressions"))
                                {
                                    var form = Form(body); string name, source;
                                    if (!form.TryGetValue("name", out name)) throw new FormatException("Enter a name to save.");
                                    if (request[1] == "/api/expressions/delete") expressions.Delete(name);
                                    else
                                    {
                                        if (!form.TryGetValue("expression", out source)) throw new FormatException("Enter an expression to save.");
                                        expressions.Save(name.Trim(), source);
                                    }
                                    SavedExpressions(stream); return;
                                }
                                Term term = Parser.Parse(Encoding.UTF8.GetString(body), expressions.Snapshot());
                                if (request[1] == "/api/evaluate/stream") StreamEvaluation(stream, term);
                                else if (request[1] == "/api/evaluate")
                                {
                                    Evaluation result = Interpreter.Evaluate(term);
                                    string json = Frame(result, "complete");
                                    Reply(stream, 200, "application/json", Encoding.UTF8.GetBytes(json));
                                }
                                else Reply(stream, 200, "image/svg+xml", Encoding.UTF8.GetBytes(Diagram.Create(term).Svg()));
                            }
                            catch (FormatException ex) { Text(stream, 400, ex.Message); }
                            catch (IOException ex) { Text(stream, 500, "Could not save expressions: " + ex.Message); }
                            catch (UnauthorizedAccessException ex) { Text(stream, 500, "Could not save expressions: " + ex.Message); }
                            return;
                        }
                        if (foreignOrigin) { Text(stream, 403, "Cross-origin requests are not allowed."); return; }
                        if (request[0] == "GET" && request[1] == "/api/expressions") { SavedExpressions(stream); return; }
                        string file = request[1] == "/" ? "index.html" : request[1] == "/styles.css" ? "styles.css" : request[1] == "/app.js" ? "app.js" : null;
                        if (request[0] != "GET" || file == null) { Text(stream, 404, "Not found."); return; }
                        Reply(stream, 200, file.EndsWith("css") ? "text/css" : file.EndsWith("js") ? "text/javascript" : "text/html", File.ReadAllBytes(Path.Combine(Root, file)));
                    }
                }
                catch (IOException) { }
                catch (SocketException) { }
            }
        }
    }
}
