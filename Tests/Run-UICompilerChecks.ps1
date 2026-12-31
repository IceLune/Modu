param([Parameter(Mandatory)][string]$Unity)

$ErrorActionPreference = 'Stop'
$data = Join-Path (Split-Path $Unity) Data
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    $response = Get-ChildItem Library/Bee/artifacts/*/Modu.UI.rsp |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (!$response) { throw 'Open the Unity project first to generate Modu.UI.rsp.' }
    $work = "Library/UICompilerChecks-$([guid]::NewGuid())"
    New-Item -ItemType Directory $work | Out-Null
    $options = Get-Content $response.FullName | Where-Object { $_ -notmatch '^-(ref)?out:|^".+\.cs"$' }
    $sources = Get-ChildItem Packages/com.icelune.modu/Modules/UI/Runtime -Filter *.cs -Recurse |
        ForEach-Object { '"{0}"' -f $_.FullName }
    ($options + $sources) | Set-Content "$work/Runtime.rsp" -Encoding utf8
    $options | Set-Content "$work/References.rsp" -Encoding utf8
    $compiler = "$data/DotNetSdkRoslyn/csc.dll"
    $dotnet = "$data/NetCoreRuntime/dotnet.exe"
    & $dotnet $compiler -noconfig "@$work/Runtime.rsp" "-out:$work/Modu.UI.dll"
    if ($LASTEXITCODE) { throw 'UI runtime compilation failed.' }
    $common = @($compiler, '-noconfig', "@$work/References.rsp", "-r:$work/Modu.UI.dll")
    & $dotnet @common "-out:$work/Pages.dll" Tests/UICompilation/Pages.cs
    if ($LASTEXITCODE) { throw 'Page compilation failed.' }
    $calls = @("-r:$work/Pages.dll", 'Tests/UICompilation/PageCalls.cs')
    & $dotnet @common @calls "-out:$work/Calls.dll"
    if ($LASTEXITCODE) { throw 'Valid cross-assembly calls failed.' }
    $output = & $dotnet @common @calls -define:UI_INVALID_CALLS "-out:$work/Invalid.dll"
    $errors = @($output | Where-Object { $_ -match 'error CS' })
    $invalid = Select-String -Path Tests/UICompilation/PageCalls.cs -Pattern '^#if UI_INVALID_CALLS$'
    $first = $invalid.LineNumber + 1
    if (!$LASTEXITCODE -or $errors.Count -lt 10) { throw "Expected ten rejected calls. $output" }
    foreach ($line in $first..($first + 9)) {
        if (!($errors -match "PageCalls\.cs\($line,\d+\): error CS(0311|1503|7036|1929|1061)")) {
            throw "Missing type error at line $line. $output"
        }
    }
    $shutdown = 'Tests/UICompilation/ShutdownPage.cs'
    & $dotnet @common "-out:$work/Shutdown.dll" $shutdown
    if ($LASTEXITCODE) { throw 'Lifecycle shutdown requests failed.' }
    $output = & $dotnet @common -define:UI_INVALID_SHUTDOWN "-out:$work/BadShutdown.dll" $shutdown
    if (!$LASTEXITCODE -or @($output -match 'error FUI002').Count -ne 2 -or
        @($output -match 'warning FUI003').Count -ne 1) {
        throw "Unexpected shutdown diagnostics. $output"
    }
    Write-Host 'UI_COMPILER_PASS'
}
finally {
    Pop-Location
}
exit 0
