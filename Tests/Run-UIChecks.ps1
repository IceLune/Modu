param([Parameter(Mandatory)][string]$Unity, [switch]$YooAsset)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$package = "$root/Packages/com.icelune.modu"
$project = Join-Path "$root/Library" ("UICheck-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path "$project/Assets","$project/Packages","$project/ProjectSettings" | Out-Null
Write-Host "UI validation project: $project"
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$project/ProjectSettings"
New-Item -ItemType Directory "$project/Assets/Modu" | Out-Null
Copy-Item "$package/Modules/UI" "$project/Assets/Modu" -Recurse
if ($YooAsset) {
    Copy-Item "$root/Packages/com.tuyoogame.yooasset" "$project/Packages" -Recurse
    New-Item -ItemType Directory -Path "$project/Assets/Resources" | Out-Null
    Copy-Item "$PSScriptRoot/YooAssetUI/PackageRegistry.asset" "$project/Assets/Resources"
    Copy-Item "$PSScriptRoot/YooAssetUI/Editor" "$project/Assets" -Recurse
    New-Item -ItemType Directory -Path "$project/Assets/TestPrefabs" | Out-Null
    Copy-Item "$PSScriptRoot/YooAssetUI/BundleCollectorSetting.asset","$PSScriptRoot/YooAssetUI/TestPrefabs.meta","$PSScriptRoot/YooAssetUI/PackageChecks.cs" "$project/Assets"
    foreach ($type in 'TestUIContext','TestPage','SecondPage','TestPopup','ChildPopup') {
        Copy-Item "$PSScriptRoot/UI/$type.cs" "$project/Assets"
    }
    $method = 'PackageBuild.Run'
    $player = 'PackageCheck.exe'
    $pass = '^UI_PACKAGE_PASS'
} else {
    Copy-Item "$PSScriptRoot/UI/*.cs" "$project/Assets"
    Copy-Item "$PSScriptRoot/UI/Editor" "$project/Assets" -Recurse
    $method = 'UIValidation.Run'
    $player = 'UICheck.exe'
    $pass = '^UI_CHECK_PASS'
}
Copy-Item "$root/Packages/com.cysharp.unitask" "$project/Packages" -Recurse
Copy-Item -LiteralPath "$root/Packages/manifest.json" -Destination "$project/Packages/manifest.json"

function Invoke-UIValidation([string]$Program, [string]$Options, [string]$Log) {
    $process = Start-Process -FilePath $Program -ArgumentList "-batchmode -nographics $Options -logFile `"$Log`"" -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(360000)) {
        $process.Kill()
        throw "Validation timed out. See $Log"
    }
    if ($process.ExitCode -ne 0 -or !(Select-String -Path $Log -Pattern $pass -Quiet)) {
        throw "Validation failed. See $Log"
    }
    Select-String -Path $Log -Pattern '^UI_[A-Z_]+_PASS'
}

Invoke-UIValidation $Unity "-projectPath `"$project`" -executeMethod $method" "$project/play.log"
Invoke-UIValidation "$project/Build/$player" '' "$project/player.log"
