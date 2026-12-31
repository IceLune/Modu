param([Parameter(Mandatory)][string]$Unity)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$package = "$root/Packages/com.icelune.modu"
$p = Join-Path ([IO.Path]::GetTempPath()) ("DebugCheck-" + [guid]::NewGuid())
Write-Host "Debug validation project: $p"
New-Item -ItemType Directory -Path "$p/Assets/Modu","$p/Packages","$p/ProjectSettings" | Out-Null
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$p/ProjectSettings"
Copy-Item -LiteralPath "$root/Packages/manifest.json" -Destination "$p/Packages/manifest.json"
Copy-Item "$package/Modules/Debug" "$p/Assets/Modu" -Recurse
Copy-Item "$root/Packages/jp.hadashikick.vcontainer" "$p/Packages" -Recurse
Copy-Item "$root/Packages/com.cysharp.unitask" "$p/Packages" -Recurse
Copy-Item "$root/Packages/com.unity.textmeshpro" "$p/Packages" -Recurse
Copy-Item "$root/Assets/TextMesh Pro" "$p/Assets" -Recurse
Copy-Item "$PSScriptRoot/Debug/*" "$p/Assets" -Recurse
function Invoke-DebugValidation([string]$Program, [string]$Options, [string]$Log) {
    $process = Start-Process -FilePath $Program -WindowStyle Hidden -PassThru -ArgumentList "-batchmode -nographics $Options -logFile `"$Log`""
    if (!$process.WaitForExit(360000)) {
        $process.Kill()
        throw "Timeout. See $Log"
    }
    if ($process.ExitCode -ne 0 -or !(Select-String -Path $Log -Pattern '^DEBUG_CHECK_PASS' -Quiet)) {
        throw "Debug validation failed. See $Log"
    }
    Write-Host "DEBUG_CHECK_PASS $Log"
}
Invoke-DebugValidation $Unity "-projectPath `"$p`" -executeMethod DebugValidation.Run" "$p/check.log"
foreach ($folder in 'Development','Release') {
    Invoke-DebugValidation "$p/$folder/Check.exe" '' "$p/$folder.log"
}
