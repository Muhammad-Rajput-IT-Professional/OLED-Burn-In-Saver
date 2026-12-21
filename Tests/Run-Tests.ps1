param([ValidateSet('All', 'Updates', 'Diagnostics')][string]$Suite = 'All')

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$testExe = Join-Path ([System.IO.Path]::GetTempPath()) ("OLEDSaver-Tests-" + [guid]::NewGuid().ToString('N') + '.exe')
$sources = @(Get-ChildItem (Join-Path $PSScriptRoot '..\*.cs') | ForEach-Object { $_.FullName })
$tests = @(Get-ChildItem (Join-Path $PSScriptRoot '*.cs') | ForEach-Object { $_.FullName })
$entry = 'SettingsTests'
if ($Suite -eq 'Diagnostics') { $entry = 'DiagnosticsTests' }
if ($Suite -eq 'Updates') {
    $sources = @((Join-Path $PSScriptRoot '..\AssemblyInfo.cs'), (Join-Path $PSScriptRoot '..\UpdateService.cs'))
    $tests = @((Join-Path $PSScriptRoot 'UpdateTests.cs'))
    $entry = 'UpdateTests'
}
try {
    & $compiler /nologo /target:exe "/main:$entry" /reference:System.Web.Extensions.dll "/win32manifest:$PSScriptRoot\..\app.manifest" "/out:$testExe" @sources @tests
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
    $start = [System.Diagnostics.ProcessStartInfo]::new($testExe)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [System.Diagnostics.Process]::Start($start)
    try {
        if (!$process.WaitForExit(60000)) {
            $process.Kill()
            $process.WaitForExit()
            throw 'Regression tests timed out.'
        }
        $output = $process.StandardOutput.ReadToEnd()
        $errors = $process.StandardError.ReadToEnd()
        Write-Output $output
        if ($errors) { Write-Output $errors }
        if ($process.ExitCode -ne 0 -or !$output.Contains('ALL TESTS PASSED')) {
            throw 'Regression tests did not complete successfully (possibly interrupted or quarantined).'
        }
    }
    finally { $process.Dispose() }
}
finally {
    if (Test-Path -LiteralPath $testExe) { Remove-Item -LiteralPath $testExe }
}
