param([Parameter(Mandatory)][string]$Unity, [switch]$YooAsset)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$package = "$root/Packages/com.icelune.modu"
$p = Join-Path ([IO.Path]::GetTempPath()) ("SceneCheck-" + [guid]::NewGuid())
Write-Host "Scene validation project: $p"
New-Item -ItemType Directory -Path "$p/Assets/Modu","$p/Packages","$p/ProjectSettings" | Out-Null
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$p/ProjectSettings"
Copy-Item "$root/Packages/com.cysharp.unitask" "$p/Packages" -Recurse
Copy-Item -LiteralPath "$root/Packages/manifest.json" -Destination "$p/Packages/manifest.json"
Copy-Item "$package/Modules/Scene" "$p/Assets/Modu" -Recurse
Copy-Item "$PSScriptRoot/Scene/Editor" "$p/Assets" -Recurse
$method = 'SceneValidation.Run'
if ($YooAsset) {
    Copy-Item "$root/Packages/com.tuyoogame.yooasset" "$p/Packages" -Recurse
    $src = "$PSScriptRoot/Scene/YooAsset"
    Copy-Item "$src/PackageChecks.cs","$src/BundleCollectorSetting.asset","$src/BundleScenes.meta" "$p/Assets"
    Copy-Item "$src/Editor/PackageBuild.cs" "$p/Assets/Editor"
    New-Item -ItemType Directory "$p/Assets/BundleScenes" | Out-Null
    $method = 'PackageBuild.Run'
} else {
    Copy-Item "$PSScriptRoot/Scene/SceneChecks.cs" "$p/Assets"
}

function Invoke-SceneValidation([string]$Program, [string]$Options, [string]$Log) {
    $process = Start-Process -FilePath $Program -WindowStyle Hidden -PassThru -ArgumentList "-batchmode -nographics $Options -logFile `"$Log`""
    if (!$process.WaitForExit(360000)) {
        $process.Kill()
        throw "Timeout. See $Log"
    }
    if ($process.ExitCode -ne 0 -or !(Select-String -Path $Log -Pattern '^SCENE_CHECK_PASS' -Quiet)) {
        throw "Scene validation failed. See $Log"
    }
    Write-Host "SCENE_CHECK_PASS $Log"
}
Invoke-SceneValidation $Unity "-projectPath `"$p`" -executeMethod $method" "$p/check.log"
Invoke-SceneValidation "$p/Build/SceneCheck.exe" '' "$p/player.log"
