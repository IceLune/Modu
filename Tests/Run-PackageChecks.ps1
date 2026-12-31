param(
    [Parameter(Mandatory)][string]$Unity,
    [ValidateSet('Fresh', 'Existing', 'Partial', 'Conflict', 'Direct', 'Disk', 'Optional')][string]$Scenario = 'Fresh',
    [string]$Repository,
    [string]$Revision
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path ([IO.Path]::GetTempPath()) ("ModuPackage-" + [guid]::NewGuid())
$project = Join-Path $work 'Host'
New-Item -ItemType Directory "$project/Assets/Editor","$project/Packages","$project/ProjectSettings" | Out-Null
Write-Host "Package validation project: $project"
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$project/ProjectSettings"
Copy-Item "$PSScriptRoot/Package/PackageValidation.cs" "$project/Assets/Editor"

$names = @('com.cysharp.unitask','jp.hadashikick.vcontainer','com.icelune.modu.protobuf','com.icelune.modu.unsafe','com.icelune.modu')
$installer = 'com.icelune.modu.installer'
if ($Scenario -eq 'Optional') { $names += @('com.cysharp.r3', 'com.cysharp.zlinq', 'com.code-philosophy.luban') }
if (!$Repository) {
    $repo = Join-Path $work 'Fixture.git'
    New-Item -ItemType Directory "$repo/Packages" | Out-Null
    foreach ($name in ($names + $installer)) {
        Copy-Item "$root/Packages/$name" "$repo/Packages" -Recurse
    }
    git -C $repo init -q
    if ($LASTEXITCODE) { throw 'Cannot initialize Git fixture.' }
    git -C $repo -c core.autocrlf=false add -f Packages
    if ($LASTEXITCODE) { throw 'Cannot stage package.' }
    git -C $repo -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit -qm 'Local UPM fixture'
    if ($LASTEXITCODE) { throw 'Cannot commit Git fixture.' }
    $Repository = 'git+' + ([uri]$repo).AbsoluteUri
}

$deps = @{}
$suffix = if ($Revision) { "#$Revision" } else { '' }
if ($Scenario -eq 'Direct') {
    foreach ($name in $names) { $deps[$name] = "${Repository}?path=/Packages/$name$suffix" }
} else {
    $deps[$installer] = "${Repository}?path=/Packages/$installer$suffix"
    New-Item -ItemType Directory "$project/Assets/InstallerChecks" | Out-Null
    Copy-Item "$PSScriptRoot/Package/InstallerValidation.cs" "$project/Assets/InstallerChecks"
    Set-Content "$project/Assets/InstallerChecks/InstallerChecks.asmref" '{"reference":"Modu.Installer.Editor"}' -Encoding ascii
    if ($Scenario -eq 'Disk') {
        $deps[$installer] = "file:$($root.Replace('\','/'))/Packages/$installer"
    }
    if ($Scenario -eq 'Conflict') {
        Copy-Item "$root/Packages/com.cysharp.unitask" "$project/Packages" -Recurse
        $path = "$project/Packages/com.cysharp.unitask/package.json"
        $old = Get-Content $path -Raw | ConvertFrom-Json
        $old.version = '1.0.0'
        [IO.File]::WriteAllText($path, ($old | ConvertTo-Json -Depth 10))
    }
    if ($Scenario -in 'Existing','Partial') {
        Copy-Item "$root/Packages/com.cysharp.unitask/Runtime" "$project/Assets/UniTask" -Recurse
    }
    if ($Scenario -eq 'Existing') {
        Copy-Item "$root/Packages/com.icelune.modu.protobuf/*.dll*","$root/Packages/com.icelune.modu.unsafe/*.dll*" "$project/Assets"
        $deps['jp.hadashikick.vcontainer'] = "${Repository}?path=/Packages/jp.hadashikick.vcontainer$suffix"
    }
}
[IO.File]::WriteAllText("$project/Packages/manifest.json", (@{dependencies=$deps} | ConvertTo-Json))

function Invoke-ModuCheck([string]$Method, [string]$Marker) {
    $log = "$project/$Method.log"
    $options = "-batchmode -nographics -projectPath `"$project`" -executeMethod $Method -logFile `"$log`""
    if ($Marker) { $options += ' -quit' }
    $process = Start-Process -FilePath $Unity -WindowStyle Hidden -PassThru -ArgumentList $options
    if (!$process.WaitForExit(300000)) {
        $process.Kill()
        throw "Validation timed out. See $log"
    }
    if ($process.ExitCode -ne 0 -or ($Marker -and !(Select-String -LiteralPath $log -Pattern "^$Marker" -Quiet))) {
        throw "Validation failed. See $log"
    }
    Write-Host "PASS $Method"
}

if ($Scenario -eq 'Optional') {
    Invoke-ModuCheck 'Modu.Installer.InstallerValidation.Optional' ''
    Invoke-ModuCheck 'Modu.Installer.InstallerValidation.VerifyOptional' 'INSTALLER_OPTIONAL_PASS'
    return
}
if ($Scenario -eq 'Conflict') {
    $before = (Get-FileHash "$project/Packages/manifest.json").Hash
    Invoke-ModuCheck 'Modu.Installer.InstallerValidation.VerifyConflict' 'INSTALLER_CONFLICT_PASS'
    if ($before -ne (Get-FileHash "$project/Packages/manifest.json").Hash) { throw 'Manifest changed on conflict.' }
    return
}
if ($Scenario -ne 'Direct') {
    Invoke-ModuCheck 'Modu.Installer.InstallerValidation.Install' ''
    $manifest = Get-Content "$project/Packages/manifest.json" -Raw | ConvertFrom-Json
    foreach ($name in $deps.Keys) {
        if ($manifest.dependencies.$name -ne $deps[$name]) { throw "Existing dependency changed: $name" }
    }
    if ($Scenario -in 'Existing','Partial' -and $manifest.dependencies.'com.cysharp.unitask') {
        throw 'Assets UniTask was duplicated.'
    }
    if ($Scenario -eq 'Existing' -and ($manifest.dependencies.'com.icelune.modu.protobuf' -or $manifest.dependencies.'com.icelune.modu.unsafe')) {
        throw 'A dependency was duplicated.'
    }
    Invoke-ModuCheck 'Modu.Installer.InstallerValidation.Verify' 'INSTALLER_REPEAT_PASS'
    if ($Scenario -eq 'Disk') { return }
}
Invoke-ModuCheck 'PackageValidation.Run' 'PACKAGE_CHECK_PASS'
