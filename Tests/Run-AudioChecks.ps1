param([Parameter(Mandatory)][string]$Unity, [switch]$YooAsset)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$package = "$root/Packages/com.icelune.modu"
$project = Join-Path ([System.IO.Path]::GetTempPath()) ("AudioCheck-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path "$project/Assets/Modu","$project/Packages","$project/ProjectSettings" | Out-Null
Write-Host "Audio validation project: $project"
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$project/ProjectSettings"
Copy-Item "$package/Modules/Audio" "$project/Assets/Modu" -Recurse
Copy-Item "$PSScriptRoot/Audio/*" "$project/Assets" -Recurse
Copy-Item "$root/Packages/com.cysharp.unitask" "$project/Packages" -Recurse
Copy-Item "$root/Packages/jp.hadashikick.vcontainer" "$project/Packages" -Recurse
# Only the disposable validation project gets PCM test signals. Keep the library GUIDs stable.
function New-AudioTestSignal([string]$Name, [string]$Guid, [int]$Frames, [int]$Frequency) {
    $path = "$project/Assets/Clips/$Name.wav"
    $writer = [IO.BinaryWriter]::new([IO.File]::Create($path))
    try {
        $writer.Write([Text.Encoding]::ASCII.GetBytes('RIFF'))
        $writer.Write([int](36 + 2 * $Frames))
        $writer.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '))
        $writer.Write([int]16)
        $writer.Write([int16]1)
        $writer.Write([int16]1)
        $writer.Write([int]22050)
        $writer.Write([int]44100)
        $writer.Write([int16]2)
        $writer.Write([int16]16)
        $writer.Write([Text.Encoding]::ASCII.GetBytes('data'))
        $writer.Write([int](2 * $Frames))
        for ($i = 0; $i -lt $Frames; $i++) {
            $writer.Write([int16](5000 * [Math]::Sin(2 * [Math]::PI * $Frequency * $i / 22050)))
        }
    } finally {
        $writer.Dispose()
    }
    Set-Content -LiteralPath "$path.meta" -Encoding ascii -Value @('fileFormatVersion: 2', "guid: $Guid", 'AudioImporter:', '  externalObjects: {}')
}

New-AudioTestSignal Dawn  df424f58a6446c1468d079f15d37c019 127008 220
New-AudioTestSignal Night 1782b92f9b2b19345ad8eaaeeabb9fc7 169344 330
New-AudioTestSignal Ping  e288f98fcf9ae274abbf5c24701dfc8a 23372  660
New-AudioTestSignal Low   8c08bd7fe14594848bab993bc6a922f9 5732   440
New-AudioTestSignal High  5bd56238472856542ab13495d43d799c 5732   880
New-AudioTestSignal Radio 24c5cce92b843e44e9cc068ea2319783 25140  550
if ($YooAsset) {
    Copy-Item "$root/Packages/com.tuyoogame.yooasset" "$project/Packages" -Recurse
}
Copy-Item -LiteralPath "$root/Packages/manifest.json" -Destination "$project/Packages/manifest.json"

function Invoke-AudioValidation([string]$Program, [string]$Options, [string]$Log) {
    $process = Start-Process -FilePath $Program -ArgumentList "-batchmode -nographics $Options -logFile `"$Log`"" -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(360000)) {
        $process.Kill()
        throw "Validation timed out. See $Log"
    }
    if ($process.ExitCode -ne 0 -or !(Select-String -Path $Log -Pattern '^AUDIO_PASS' -Quiet)) {
        throw "Validation failed. See $Log"
    }
    Select-String -Path $Log -Pattern '^AUDIO_PASS','^Audio crossfade'
}

Invoke-AudioValidation $Unity "-projectPath `"$project`" -executeMethod AudioValidation.Run" "$project/play.log"
Invoke-AudioValidation "$project/Build/AudioCheck.exe" '' "$project/player.log"
