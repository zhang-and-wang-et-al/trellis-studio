<#
  Richtet Trellis Studio ein: holt Laufzeitumgebung, Modelle und Programm aus dem Zweig "modelle" dieses Repositorys.
  Kann jederzeit abgebrochen und neu gestartet werden, fertige Teile werden nicht noch einmal geladen.
    -Nur <Text>   nur Dateien, deren Pfad diesen Text enthaelt (zum Testen)
#>
param([string]$Nur = "")
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Root = Split-Path -Parent $PSScriptRoot
$Store = Join-Path $Root "payload\git"
$Branch = "modelle"
$PartsPerStore = 10      # the temporary git store is emptied after this many parts, so it never needs more than about 1 GB

function Say($t, $c = "Gray") { Write-Host $t -ForegroundColor $c }
function Stop-Setup($t) { Write-Host ""; Say $t Red; exit 1 }

# git writes progress to stderr, which Windows PowerShell would treat as an error. cmd keeps binary output intact.
function Invoke-Git([string]$arguments, [string]$outFile = "") {
    $redirect = if ($outFile) { "> `"$outFile`"" } else { "> nul" }
    & cmd.exe /d /c "git $arguments $redirect 2> `"$Store.log`""
    return $LASTEXITCODE
}
function Get-Hash($file) { (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() }

function New-Store {
    if (Test-Path $Store) { Remove-Item -Recurse -Force $Store }
    New-Item -ItemType Directory -Force (Split-Path $Store) | Out-Null
    [void](Invoke-Git "init -q --bare `"$Store`"")
    [void](Invoke-Git "-C `"$Store`" remote add origin `"$Url`"")
    for ($i = 1; $i -le 5; $i++) {
        if ((Invoke-Git "-C `"$Store`" fetch --filter=blob:none --depth 1 origin ${Branch}:refs/remotes/origin/$Branch") -eq 0) { return }
        Start-Sleep (5 * $i)
    }
    Stop-Setup ("Der Zweig '$Branch' ist nicht erreichbar. Hast du Internet und Zugriff auf das Repository?`n" + (Get-Content "$Store.log" -Raw))
}

function Get-Part($part, $target) {
    for ($i = 1; $i -le 6; $i++) {
        if ((Invoke-Git "-C `"$Store`" cat-file blob refs/remotes/origin/${Branch}:$($part.file)" $target) -eq 0 -and (Get-Hash $target) -eq $part.sha256) { return }
        Say "    Verbindung unterbrochen, Versuch $i ..." Yellow
        Start-Sleep (5 * $i)
        New-Store
    }
    Stop-Setup "Ein Teil liess sich nicht laden. Starte EINRICHTEN.bat einfach noch einmal, es geht dann hier weiter."
}

Say "Trellis Studio einrichten" Cyan
Say "-------------------------"
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { Stop-Setup "Git fehlt. Bitte installieren: https://git-scm.com/download/win" }
$Url = & git -C $Root remote get-url origin
if (-not $Url) { Stop-Setup "Dieser Ordner ist keine Kopie des Repositorys. Bitte mit 'git clone' holen, nicht als ZIP." }
if (-not (Get-Command nvidia-smi -ErrorAction SilentlyContinue)) { Say "Achtung: Keine NVIDIA-Grafikkarte gefunden. Ohne sie laesst sich nichts erzeugen." Yellow }

New-Store
$manifestFile = Join-Path $Root "payload\manifest.json"
if ((Invoke-Git "-C `"$Store`" cat-file blob refs/remotes/origin/${Branch}:manifest.json" $manifestFile) -ne 0) { Stop-Setup "Die Dateiliste liess sich nicht laden." }
$manifest = Get-Content $manifestFile -Raw -Encoding UTF8 | ConvertFrom-Json
$files = @($manifest.files | Where-Object { $_.complete -and (!$Nur -or $_.path -like "*$Nur*") })
$stampFolder = Join-Path $Root "payload\fertig"
New-Item -ItemType Directory -Force $stampFolder | Out-Null
function Stamp($f) { Join-Path $stampFolder (($f.path -replace '[\\/]', '_') + ".sha256") }
# Done = stamp with the right hash, and the result is really there.
function Test-Done($f) {
    if (-not (Test-Path (Stamp $f)) -or (Get-Content (Stamp $f)) -ne $f.sha256) { return $false }
    if ($f.path -like "runtime/*") { return Test-Path (Join-Path $Root "runtime\ComfyUI_windows_portable\python_embeded\python.exe") }
    if ($f.path -like "app/*") { return Test-Path (Join-Path $Root "app\TrellisStudio.exe") }
    $p = Join-Path $Root $f.path
    return (Test-Path $p) -and (Get-Item $p).Length -eq $f.bytes
}
$open = @($files | Where-Object { -not (Test-Done $_) })
$bytes = ($open | Measure-Object bytes -Sum).Sum
$need = $bytes + 2GB
if ($open | Where-Object { $_.path -like "runtime/*" }) { $need += 8GB }
$free = (New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($Root))).AvailableFreeSpace
Say ("{0} von {1} Dateien fehlen noch ({2:N1} GB). Frei: {3:N0} GB." -f $open.Count, $files.Count, ($bytes / 1GB), ($free / 1GB))
if ($free -lt $need) { Stop-Setup ("Zu wenig Platz: gebraucht werden etwa {0:N0} GB." -f ($need / 1GB)) }

$n = 0; $used = 0
foreach ($f in $open) {
    $n++
    $isArchive = $f.path -like "runtime/*" -or $f.path -like "app/*"
    $target = if ($isArchive) { Join-Path $Root "payload\$(Split-Path $f.path -Leaf)" } else { Join-Path $Root $f.path }
    New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
    Say ("[{0}/{1}] {2} ({3:N0} MB)" -f $n, $open.Count, $f.path, ($f.bytes / 1MB)) White

    if (-not ((Test-Path $target) -and (Get-Item $target).Length -eq $f.bytes -and (Get-Hash $target) -eq $f.sha256)) {
        $partial = "$target.unfertig"; $piece = Join-Path $Root "payload\teil.bin"
        $out = [IO.File]::Open($partial, 'OpenOrCreate')
        try {
            $done = [int][Math]::Floor($out.Length / $manifest.part_bytes)
            $out.SetLength($done * $manifest.part_bytes); [void]$out.Seek(0, 'End')
            for ($i = $done; $i -lt $f.parts.Count; $i++) {
                if ($used -ge $PartsPerStore) { New-Store; $used = 0 }
                Get-Part $f.parts[$i] $piece; $used++
                $in = [IO.File]::OpenRead($piece); try { $in.CopyTo($out) } finally { $in.Close() }
                Write-Host ("`r    {0} von {1} Teilen" -f ($i + 1), $f.parts.Count) -NoNewline
            }
        } finally { $out.Close() }
        Write-Host ""
        if (Test-Path $piece) { Remove-Item $piece }
        if ((Get-Hash $partial) -ne $f.sha256) { Remove-Item $partial; Stop-Setup "$($f.path) ist beschaedigt angekommen. Starte EINRICHTEN.bat noch einmal." }
        Move-Item -Force $partial $target
    }

    if ($f.path -like "runtime/*") {
        Say "    wird entpackt (ein paar Minuten) ..."
        New-Item -ItemType Directory -Force (Join-Path $Root "runtime") | Out-Null
        & "$env:SystemRoot\System32\tar.exe" -xf $target -C (Join-Path $Root "runtime")
        if ($LASTEXITCODE -ne 0) { Stop-Setup "Das Entpacken der Laufzeitumgebung ist fehlgeschlagen. Ist genug Platz frei?" }
        Remove-Item $target
    }
    elseif ($f.path -like "app/*") {
        if (Get-Process TrellisStudio -ErrorAction SilentlyContinue) { Stop-Setup "Bitte Trellis Studio schliessen und EINRICHTEN.bat noch einmal starten." }
        $app = Join-Path $Root "app"
        if (Test-Path $app) { Remove-Item -Recurse -Force $app }
        Expand-Archive -LiteralPath $target -DestinationPath $app
        Remove-Item $target
    }
    Set-Content -Path (Stamp $f) -Value $f.sha256
}
Remove-Item -Recurse -Force $Store
Write-Host ""
Say "Fertig. Starte jetzt START.bat." Green
