[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [string]$GameDir = 'C:/Program Files (x86)/Steam/steamapps/common/Ski Lines',
    [Parameter(ParameterSetName = 'Install')][switch]$SkipBuild,
    [Parameter(ParameterSetName = 'Check')][switch]$CheckOnly,
    [Parameter(ParameterSetName = 'Remove')][switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path.TrimEnd('\')
$stateDir = Join-Path (Split-Path $PSScriptRoot -Parent) '.local/editor-relief'
$manifestPath = Join-Path $stateDir 'installed.json'
$supportedGameHashes = @(
    '7FAB435983217BF9EF6518C18240C27DAB5CA257396853DF1792BAEBA5B680E6'
    '9D62BAE9413DEDFE29274C40F24AF8DEAAD6906E3D9CEE5A30E192AB3A5EEFBB'
    '54741E38360F90D1348E1F4E2323969508291B2E49636BB271D1958DC7A72BE4'
)

function GamePath([string]$Relative) {
    $path = [IO.Path]::GetFullPath((Join-Path $GameDir $Relative))
    if (!$path.StartsWith($GameDir + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Chemin hors du jeu.' }
    for ($dir = $path; $dir.Length -ge $GameDir.Length; $dir = Split-Path $dir -Parent) {
        if ((Test-Path -LiteralPath $dir) -and ((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Lien inattendu dans le chemin $dir"
        }
        if ($dir -eq $GameDir) { break }
    }
    $path
}

function Assert-GameStopped {
    $running = Get-Process -Name 'Ski Lines' -ErrorAction SilentlyContinue | Where-Object { !$_.Path -or $_.Path -eq $gameExe }
    if ($running) { throw 'Fermer Ski Lines avant de modifier le mod.' }
}

$gameExe = GamePath 'Ski Lines.exe'
$assembly = GamePath 'Ski Lines_Data/Managed/Assembly-CSharp.dll'
$destination = GamePath 'BepInEx/plugins/EditorRelief/SkiLines.EditorRelief.dll'
if (!(Test-Path -LiteralPath $gameExe -PathType Leaf)) { throw 'Jeu complet introuvable.' }
$installed = Test-Path -LiteralPath $destination -PathType Leaf
$prior = if (Test-Path -LiteralPath $manifestPath) { Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json }
if ($prior -and ($prior.gameDir -ne $GameDir -or $prior.destination -ne $destination)) { throw 'Le manifeste concerne une autre installation.' }
$owned = $installed -and $prior -and (Get-FileHash -LiteralPath $destination).Hash -eq $prior.sha256
$gameHash = if (Test-Path -LiteralPath $assembly) { (Get-FileHash -LiteralPath $assembly).Hash }
$supported = $gameHash -in $supportedGameHashes
if ($CheckOnly) {
    [pscustomobject]@{ installed = $installed; hashVerified = [bool]$owned; supportedGame = $supported; path = $destination }
    return
}
Assert-GameStopped
if ($installed -and !$owned) { throw 'DLL existante non gérée ou modifiée. Aucun fichier remplacé.' }
if ($Uninstall) {
    if ($owned) { Remove-Item -LiteralPath $destination -ErrorAction Stop }
    if ($prior) { Remove-Item -LiteralPath $manifestPath -ErrorAction Stop }
    if (Test-Path -LiteralPath $destination) { throw 'La DLL est toujours présente.' }
    Write-Output 'Relief réel retiré.'
    return
}
if (!$supported) { throw 'Cette version de Ski Lines doit être revalidée avant installation.' }
foreach ($file in @('winhttp.dll', 'doorstop_config.ini', 'BepInEx/core/BepInEx.dll', 'BepInEx/core/0Harmony.dll')) {
    if (!(Test-Path -LiteralPath (GamePath $file) -PathType Leaf)) { throw 'BepInEx 5 doit être installé dans le jeu complet.' }
}
if ((Get-Content -LiteralPath (GamePath 'doorstop_config.ini') -Raw) -notmatch '(?m)^enabled\s*=\s*true\s*$') { throw 'BepInEx est désactivé.' }
if (!$SkipBuild) {
    & dotnet build (Join-Path $PSScriptRoot 'SkiLines.EditorRelief.csproj') -c Release -o "$stateDir/build" "-p:GameDir=$GameDir" "-p:BaseIntermediateOutputPath=$stateDir/obj/" --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Compilation en échec.' }
}
$source = Join-Path $stateDir 'build/SkiLines.EditorRelief.dll'
$sha = (Get-FileHash -LiteralPath $source).Hash
$version = [Reflection.AssemblyName]::GetAssemblyName($source).Version.ToString(3)
if ($owned -and $sha -eq $prior.sha256) {
    Write-Output 'Relief réel est déjà installé.'
    return
}
Assert-GameStopped
if ((Get-FileHash -LiteralPath $assembly).Hash -ne $gameHash) { throw 'Le jeu a changé pendant la compilation.' }
if ($installed -and (Get-FileHash -LiteralPath $destination).Hash -ne $prior.sha256) { throw 'La DLL a changé pendant la compilation.' }
$directory = Split-Path $destination -Parent
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$suffix = [guid]::NewGuid().ToString('N')
$pending = Join-Path $directory "$suffix.pending"
$rollback = Join-Path $directory "$suffix.rollback"
$nextManifest = Join-Path $stateDir "$suffix.json"
$priorManifest = Join-Path $stateDir "$suffix.rollback"
try {
    Copy-Item -LiteralPath $source -Destination $pending
    if ((Get-FileHash -LiteralPath $pending).Hash -ne $sha) { throw 'La copie de la DLL est incomplète.' }
    @{ gameDir = $GameDir; destination = $destination; version = $version; sha256 = $sha; gameSha256 = $gameHash } |
        ConvertTo-Json | Set-Content -LiteralPath $nextManifest -Encoding UTF8
    if ($installed) { [IO.File]::Replace($pending, $destination, $rollback) }
    else { [IO.File]::Move($pending, $destination) }
    try {
        if (Test-Path -LiteralPath $manifestPath) { [IO.File]::Replace($nextManifest, $manifestPath, $priorManifest) }
        else { [IO.File]::Move($nextManifest, $manifestPath) }
    } catch {
        if (Test-Path -LiteralPath $rollback) { [IO.File]::Replace($rollback, $destination, $pending) }
        else { Remove-Item -LiteralPath $destination -ErrorAction Stop }
        throw
    }
} finally {
    foreach ($temporary in @($pending, $nextManifest)) {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -ErrorAction Stop }
    }
}
foreach ($temporary in @($rollback, $priorManifest)) {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -ErrorAction Stop }
}
if ((Get-FileHash -LiteralPath $destination).Hash -ne $sha) { throw 'Empreinte de la DLL installée inattendue.' }
Write-Output 'Relief réel installé pour le jeu complet. Ouvrir Nouvelle carte dans le menu Workshop.'
