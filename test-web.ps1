$ErrorActionPreference = 'Stop'
$port = 15080
$baseUrl = "http://localhost:$port"
$executable = [IO.File]::ReadAllBytes("$PSScriptRoot\LambdaDiagrams.exe")
$peOffset = [BitConverter]::ToInt32($executable, 0x3c)
if ([BitConverter]::ToUInt16($executable, $peOffset + 92) -ne 2) { throw 'Windows app must use the GUI subsystem so no console window is created.' }
function Read-ResponseText($response) {
    if ($response.Content -is [byte[]]) { return [Text.Encoding]::UTF8.GetString($response.Content) }
    return $response.Content
}
function Read-FinalFrame($response) {
    $trace = (Read-ResponseText $response).TrimEnd()
    return $trace.Substring($trace.LastIndexOf([char]10) + 1) | ConvertFrom-Json
}
$serverInfo = New-Object Diagnostics.ProcessStartInfo
$serverInfo.FileName = "$PSScriptRoot\LambdaDiagrams.exe"
$serverInfo.UseShellExecute = $false
$serverInfo.CreateNoWindow = $true
$serverInfo.WindowStyle = 'Hidden'
$savedData = Join-Path $PSScriptRoot ('.browser-qa\web-' + [Guid]::NewGuid().ToString('N'))
$serverInfo.Arguments = "$port --no-browser --data-directory=`"$savedData`""
$server = [Diagnostics.Process]::Start($serverInfo)
try {
    $ready = $false
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        try { $page = Invoke-WebRequest -UseBasicParsing -Uri $baseUrl; $ready = $true; break }
        catch { if ($server.HasExited) { throw 'Test server exited.' }; Start-Sleep -Milliseconds 100 }
    }
    if (-not $ready) { throw 'Test server did not start.' }
    if ($page.Content -notmatch 'TROMP VIEWPORT' -or $page.Content -notmatch 'name="viewport"') { throw 'HTML page missing expected content.' }
    if ($page.Content -notmatch 'href="\./styles.css"' -or $page.Content -notmatch 'src="\./app.js"') { throw 'Assets must resolve beside the HTML file as well as over HTTP.' }
    foreach ($asset in @('styles.css', 'app.js')) {
        $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/$asset"
        if ($response.StatusCode -ne 200 -or $response.Content.Length -lt 1000) { throw "Missing asset $asset" }
        $expectedType = if ($asset -eq 'styles.css') { 'text/css' } else { 'text/javascript' }
        if ($response.Headers['Content-Type'] -notmatch $expectedType) { throw "Incorrect content type for $asset" }
    }
    $savedResponse = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/expressions" -Method Post -Body @{ name = 'square'; expression = '\x.* x x' }
    if (($savedResponse.Content | ConvertFrom-Json)[0].name -ne 'square') { throw 'Saved name was not returned.' }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate" -Method Post -ContentType 'text/plain' -Body 'square 5'
    if (($response.Content | ConvertFrom-Json).value -ne '25') { throw 'Custom word did not evaluate.' }
    if (-not (Test-Path -LiteralPath (Join-Path $savedData 'expressions.xml'))) { throw 'Saved expressions were not written to disk.' }
    $body = [Text.Encoding]::UTF8.GetBytes('\x.\y.x y')
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/diagram" -Method Post -ContentType 'text/plain; charset=utf-8' -Body $body
    $xml = New-Object Xml.XmlDocument
    $xml.LoadXml($response.Content)
    if ($xml.DocumentElement.LocalName -ne 'svg' -or $response.Content -notmatch '#ffffff' -or $response.Content -notmatch '#000000') { throw 'Diagram endpoint did not return white-on-black SVG.' }
    if ($response.Headers['Content-Type'] -notmatch 'image/svg\+xml') { throw 'Incorrect SVG content type.' }
    $addition = [Text.Encoding]::UTF8.GetBytes('(\m n f x.m f (n f x)) 2 3')
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate" -Method Post -ContentType 'text/plain; charset=utf-8' -Body $addition
    $result = $response.Content | ConvertFrom-Json
    if ($result.value -ne '5' -or $result.steps -le 0 -or $result.svg -notmatch '<svg') { throw 'Evaluation API did not return 5 and a result diagram.' }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate/stream" -Method Post -ContentType 'text/plain; charset=utf-8' -Body $addition
    if ($response.Headers['Content-Type'] -notmatch 'application/x-ndjson') { throw 'Trace endpoint is not a newline-delimited stream.' }
    $frames = @((Read-ResponseText $response) -split "`n" | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json })
    if ($frames[-1].type -ne 'complete' -or $frames[-1].value -ne '5' -or $frames.Count -ne ($result.steps + 2)) { throw "Trace omitted reductions or completion: $($frames.Count) frames, expected $($result.steps + 2), last $($frames[-1].type), value $($frames[-1].value), message $($frames[-1].message)." }
    for ($index = 0; $index -lt $frames.Count - 1; $index++) {
        if ($frames[$index].type -ne 'step' -or $frames[$index].steps -ne $index -or $frames[$index].svg -notmatch '<svg' -or -not $frames[$index].expression) { throw "Invalid trace frame $index" }
        if ($index -gt 0 -and (-not $frames[$index].motion.redex -or -not $frames[$index].motion.parameter)) { throw 'Reduction is missing semantic animation data.' }
    }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate/stream" -Method Post -ContentType 'text/plain' -Body '2'
    $normalFrames = @((Read-ResponseText $response) -split "`n" | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json })
    if ($normalFrames.Count -ne 2 -or $normalFrames[0].steps -ne 0 -or $normalFrames[-1].type -ne 'complete') { throw 'Normal-form trace failed.' }
    foreach ($example in @(@('+ 2 (* 3 4)', '14'), @('/ 4 2', '2'), @('(\x.* x x) 5', '25'), @('^ 2 3', '8'))) {
        $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate" -Method Post -ContentType 'text/plain' -Body $example[0]
        $math = $response.Content | ConvertFrom-Json
        if ($math.value -ne $example[1] -or $math.mathSteps -ne 0 -or $math.steps -ne $math.betaSteps -or $math.betaSteps -lt 1) { throw "Pure Church arithmetic API failed: $($example[0])" }
    }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate/stream" -Method Post -ContentType 'text/plain' -Body '(\x.+ x 1) 2'
    $mixed = @((Read-ResponseText $response) -split "`n" | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json })
    if (($mixed | Where-Object { $_.type -eq 'step' -and $_.steps -gt 0 -and $_.motion.kind -ne 'beta' }) -or $mixed[-1].value -ne '3') { throw 'Math stream contained non-beta steps.' }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate" -Method Post -ContentType 'text/plain' -Body '+ * *'
    $higher = $response.Content | ConvertFrom-Json
    if ($null -ne $higher.value -or $higher.expression -notmatch '\u03bb' -or $higher.mathSteps -ne 0 -or $higher.svg -match '<text ') { throw 'Higher-order arithmetic did not return a closed lambda function.' }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate/stream" -Method Post -ContentType 'text/plain' -Body '/ 4 2'
    $quotientLines = (Read-ResponseText $response).TrimEnd() -split "`n"
    $quotientResult = $quotientLines[-1] | ConvertFrom-Json
    if ($quotientResult.type -ne 'complete' -or $quotientResult.value -ne '2' -or $quotientResult.mathSteps -ne 0) { throw 'Church quotient could not animate to completion within the trace budget.' }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate/stream" -Method Post -ContentType 'text/plain' -Body '/ 1 0'
    $zero = Read-FinalFrame $response
    if ($zero.type -ne 'error' -or $zero.message -notmatch 'limit') { throw 'Nonterminating Church division did not stop at a limit.' }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate/stream" -Method Post -ContentType 'text/plain' -Body '(\x.x x) (\x.x x)'
    $limited = Read-FinalFrame $response
    if ($limited.type -ne 'error' -or $limited.message -notmatch 'limit' -or (Read-ResponseText $response) -match '"type":"complete"') { throw 'Divergent stream was reported as completed.' }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate" -Method Post -ContentType 'text/plain' -Body '-3'
    if (($response.Content | ConvertFrom-Json).value -ne '-3') { throw 'Signed literal evaluation failed.' }
    try {
        Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate" -Method Post -ContentType 'text/plain' -Body '(\x.x x) (\x.x x)' | Out-Null
        throw 'Divergent expression was not stopped.'
    } catch [Net.WebException] {
        if ([int]$_.Exception.Response.StatusCode -ne 400) { throw }
    }
    try {
        Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/diagram" -Method Post -Body '\x.' | Out-Null
        throw 'Invalid input accepted.'
    } catch [Net.WebException] {
        if ([int]$_.Exception.Response.StatusCode -ne 400) { throw }
    }
    try {
        Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/diagram" -Method Post -Body 'x' -Headers @{ Origin = 'https://example.com' } | Out-Null
        throw 'Cross-origin input accepted.'
    } catch [Net.WebException] {
        if ([int]$_.Exception.Response.StatusCode -ne 403) { throw }
    }
    try {
        Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/LambdaDiagrams.cs" | Out-Null
        throw 'Source file was served.'
    } catch [Net.WebException] {
        if ([int]$_.Exception.Response.StatusCode -ne 404) { throw }
    }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/shutdown" -Method Post -Body ''
    if ($response.StatusCode -ne 200 -or -not $server.WaitForExit(3000)) { throw 'Quit App did not stop the hidden server.' }
    $server = [Diagnostics.Process]::Start($serverInfo)
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/expressions"
    if (($response.Content | ConvertFrom-Json)[0].name -ne 'square') { throw 'Saved name was lost after server restart.' }
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/evaluate" -Method Post -ContentType 'text/plain' -Body 'square 2'
    if (($response.Content | ConvertFrom-Json).value -ne '4') { throw 'Saved name did not work after restart.' }
    Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/expressions/delete" -Method Post -Body @{ name = 'square' } | Out-Null
    $response = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/expressions"
    if (($response.Content | ConvertFrom-Json).Count -ne 0) { throw 'Saved name was not deleted.' }
    Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/api/shutdown" -Method Post -Body '' | Out-Null
    $server.WaitForExit(3000) | Out-Null
    Write-Host 'Passed web checks: assets, rendering, beta traces, saved-name evaluation and persistence across server restarts, deletion, origin checks, and shutdown.'
} finally {
    if (-not $server.HasExited) { $server.Kill(); $server.WaitForExit() }
}
