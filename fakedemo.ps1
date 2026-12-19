# FakeDemo: installs the fake demo configs and plugins into CS2 and takes them out again.
# The launcher window (launcher.ps1, started by FakeDemo.cmd) runs the same commands.
#
#   fakedemo.ps1 play        cfg + binds, plugins on, start CS2, wait until it closes, plugins off
#   fakedemo.ps1 off         take plugins out of CS2 (safe to run any time CS2 is closed)
#   fakedemo.ps1 status      what is installed where
#   fakedemo.ps1 cfg         copy configs and rebuild fd_unfake.cfg from your Steam binds
#   fakedemo.ps1 update      download the newest release from GitHub over this folder
#   fakedemo.ps1 previews    download workshop map previews (launcher, in background)
#   fakedemo.ps1 check       write the newest release to Documents\FakeDemo\latest.json (launcher, in background)
#   fakedemo.ps1 hlae        check for an HLAE update, then open HLAE
#   fakedemo.ps1 hlae-update check or update the installed HLAE without opening it
#   fakedemo.ps1 uninstall   plugins off and configs removed from CS2
#   fakedemo.ps1 migrate -From <old fakedemo folder>   move old recordings / takes to Documents\FakeDemo
#   fakedemo.ps1 on          plugins on WITHOUT starting the game (advanced: remember to run off)
#
# Ban safety: plugins are only in the game while CS2 runs with -insecure. 'play' turns them
# off itself after the game closes; never start CS2 from Steam while they are on.
# Settings (CS2 folder, Steam account, launch options) are in Documents\FakeDemo\settings.json.
param(
  [Parameter(Position = 0)][string]$Command = "status",
  [string]$From
)
$ErrorActionPreference = "Stop"
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Version = (Get-Content (Join-Path $Here "VERSION") -Raw).Trim()
# FAKEDEMO_DATA: alternate profile, also passed explicitly to CS2 because Steam does not forward the launch environment.
$Data = if ($env:FAKEDEMO_DATA) { $env:FAKEDEMO_DATA } else { Join-Path ([Environment]::GetFolderPath("MyDocuments")) "FakeDemo" }
$SettingsFile = Join-Path $Data "settings.json"
$ManifestFile = Join-Path $Data "installed.json"
$LogFile = Join-Path $Data "last.log"
$MetamodLine = "`t`t`tGame`tcsgo/addons/metamod"
$OwnTrees = "addons\metamod", "addons\counterstrikesharp", "addons\BotController"
# netcon for this session only, when a workshop map has to be typed into the running game
# and no own port is set in the launcher. CS2 listens on every interface while it runs, so the
# password is new every run
$SessionPort = 29121
$SessionPass = -join ((48..57) + (97..122) | Get-Random -Count 16 | ForEach-Object { [char]$_ })
$CfgFiles = "fd.cfg", "fd_actions.cfg", "fd_blank.cfg", "fd_fake.cfg", "fd_help.cfg", "fd_user.cfg", "fd_unfake.cfg", "gamemode_custom_server.cfg",
  "fd_ws.cfg", "fd_ws_list.cfg", "fd_own.cfg", "fd_watch.cfg", "fd_hlae.cfg", "fd_hlae_own.cfg", "v3_path_rec.cfg", "v3_path_js.cfg"
$UserCfgDir = Join-Path $Data "configs"
$KeysFile = Join-Path $Data "keys.json"

# Every action that has a key in fake mode: the command, the default key ("" = none), the launcher's text,
# the line in fdhelp. Save explicit choices (including empty keys) in keys.json, so a new
# version keeps them; fd_user.cfg and fd_help.cfg get their key lines from here when the configs go in.
$KeyActions = @(
  @{ Cmd = "fm_menu";         Key = "h";         Group = "Меню и запись"; Text = "Меню FakeMimic (H-меню)";               Help = "FakeMimic menu (needs plugins)" }
  @{ Cmd = "fm_rectoggle";    Key = "n";         Group = "Меню и запись"; Text = "Записать мувмент / сохранить";          Help = "record a movement / stop and save it" }
  @{ Cmd = "fm_take";         Key = "F8";        Group = "Меню и запись"; Text = "Записать демку / остановить"; Help = "record a demo with the bots / stop it" }
  @{ Cmd = "fm_cancel";       Key = "F7";        Group = "Меню и запись"; Text = "Отменить запись (не сохранять)";        Help = "cancel the movement / demo being recorded" }
  @{ Cmd = "fd_stoprec";      Key = "DEL";       Group = "Меню и запись"; Text = "Остановить запись демки"; Help = "stop recording the demo" }
  @{ Cmd = "fd_watchlast";    Key = "F9";        Group = "Меню и запись"; Text = "Смотреть последнюю демку папки";        Help = "watch the newest demo of the folder" }
  @{ Cmd = "fm_bots";         Key = "l";         Group = "Боты";          Text = "Боты с мувментами: старт / стоп";       Help = "assigned bots start / stop" }
  @{ Cmd = "fm_loop";         Key = "INS";       Group = "Боты";          Text = "Боты играют один раз / по кругу";       Help = "bots play once / in a loop" }
  @{ Cmd = "fd_addt";         Key = ".";         Group = "Боты";          Text = "Добавить бота T";                       Help = "add a T bot (max 8)" }
  @{ Cmd = "fd_addct";        Key = ",";         Group = "Боты";          Text = "Добавить бота CT";                      Help = "add a CT bot (max 8)" }
  @{ Cmd = "fd_botkick";      Key = "BACKSPACE"; Group = "Боты";          Text = "Убрать всех ботов";                     Help = "remove all bots" }
  @{ Cmd = "fd_botplace";     Key = "p";         Group = "Боты";          Text = "Поставить бота, куда смотришь";         Help = "place a bot where you aim" }
  @{ Cmd = "fd_botstop";      Key = "o";         Group = "Боты";          Text = "Обычные боты: стоят / ходят";           Help = "bots stop / go" }
  @{ Cmd = "fd_botkill";      Key = "k";         Group = "Боты";          Text = "Убить всех ботов";                      Help = "kill all bots" }
  @{ Cmd = "fd_wallhack";     Key = "j";         Group = "Wallhack";      Text = "Боты сквозь стены";                     Help = "bots through walls on / off (needs plugins)" }
  @{ Cmd = "fw_paths";        Key = "HOME";      Group = "Wallhack";      Text = "Пути мувментов";                        Help = "movement paths on / off" }
  @{ Cmd = "fw_progress";     Key = "END";       Group = "Wallhack";      Text = "Пути: цвет по близости бота (Progress)"; Help = "path progress colours on / off" }
  @{ Cmd = "fd_restart";      Key = "F1";        Group = "Игрок";         Text = "Рестарт раунда";                        Help = "restart round (everyone respawns)" }
  @{ Cmd = "fd_kit1";         Key = "F2";        Group = "Игрок";         Text = "Набор AK (+ пистолет, гранаты, броня)"; Help = "AK kit" }
  @{ Cmd = "fd_kit2";         Key = "F3";        Group = "Игрок";         Text = "Набор AWP (+ пистолет, гранаты, броня)"; Help = "AWP kit" }
  @{ Cmd = "+fd_noclip";      Key = "v";         Group = "Игрок";         Text = "Noclip (держать)";                      Help = "hold: noclip" }
  @{ Cmd = "fd_god";          Key = "t";         Group = "Игрок";         Text = "God: выкл / без смерти / пули насквозь"; Help = "god mode: off / no death / ghost (needs plugins)" }
  @{ Cmd = "fd_clear";        Key = "x";         Group = "Игрок";         Text = "Убрать красные кресты попаданий";       Help = "clear red debug crosses" }
  @{ Cmd = "+fd_fast";        Key = "z";         Group = "Камера и время"; Text = "Скорость x10 (держать)";              Help = "hold: speed x10" }
  @{ Cmd = "fd_slow";         Key = "MOUSE5";    Group = "Камера и время"; Text = "Замедление x0.5 / x1";                Help = "speed x0.5 / x1" }
  @{ Cmd = "fd_cam";          Key = "RSHIFT";    Group = "Камера и время"; Text = "Камера: сзади / лицо / от первого лица"; Help = "3rd person behind / face / 1st person" }
  @{ Cmd = "fd_maya";         Key = "ENTER";     Group = "Камера и время"; Text = "Maya-режим (мышь крутит модель)";     Help = "maya mode in 3rd person" }
  @{ Cmd = "fm_open folders"; Key = ""; Group = "Разделы меню"; Text = "Папки"; Help = "folders" }
  @{ Cmd = "fm_open movements"; Key = ""; Group = "Разделы меню"; Text = "Мувменты"; Help = "movements" }
  @{ Cmd = "fm_open modules"; Key = ""; Group = "Разделы меню"; Text = "Модули"; Help = "modules" }
  @{ Cmd = "fm_open configs"; Key = ""; Group = "Разделы меню"; Text = "Конфиги"; Help = "configs" }
  @{ Cmd = "fm_open skins"; Key = ""; Group = "Разделы меню"; Text = "Скины"; Help = "skins" }
  @{ Cmd = "fm_open mods"; Key = ""; Group = "Разделы меню"; Text = "Оружие из модов"; Help = "mod weapons" }
  @{ Cmd = "fm_open demos"; Key = ""; Group = "Разделы меню"; Text = "Демки"; Help = "demos" }
  @{ Cmd = "fm_open wallhack"; Key = ""; Group = "Разделы меню"; Text = "Настройки Wallhack"; Help = "wallhack settings" }
  @{ Cmd = "fm_collisions"; Key = ""; Group = "Разделы меню"; Text = "Переключить столкновения"; Help = "toggle collisions" }
)

# the actions with the keys in use now: the default, or the one chosen in the launcher ("" = no key)
function Key-Binds {
  $chosen = @{}
  if (Test-Path $KeysFile) {
    try { (Get-Content $KeysFile -Raw -Encoding UTF8 | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $chosen[$_.Name] = [string]$_.Value } } catch { }
  }
  foreach ($a in $KeyActions) {
    $b = $a.Clone()
    if ($chosen.ContainsKey($a.Cmd)) { $b.Key = $chosen[$a.Cmd] }
    elseif ($a.Cmd -ne 'fm_menu' -and $b.Key -and $chosen['fm_menu'] -eq $b.Key) {
      # Older sparse profiles did not write the displaced default alongside their explicit menu shortcut.
      $b.Key = ""
    }
    [pscustomobject]$b
  }
}

function Save-KeyBinds($binds, $edit = $null) {
  $gate = New-Object Threading.Mutex($false, 'Local\FakeDemo.KeyBinds')
  try {
    try { $locked = $gate.WaitOne(3000) } catch [Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { throw "keys.json is busy" }
    $o = [ordered]@{}
    if (Test-Path $KeysFile) {
      (Get-Content $KeysFile -Raw -Encoding UTF8 | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $o[$_.Name] = [string]$_.Value }
    }
    # A launcher page may predate a change in the overlay. Merge only the edited command.
    if ($edit) {
      $binds = @(Key-Binds)
      foreach ($b in $binds) {
        if ($b.Cmd -eq $edit.Cmd) { $b.Key = $edit.Key }
        elseif ($edit.Key -and $b.Key -eq $edit.Key) { $b.Key = "" }
      }
    }
    $menu = @($binds | Where-Object { $_.Cmd -eq 'fm_menu' })
    if ($menu.Count -and (-not $menu[0].Key -or @($binds | Where-Object { $_.Cmd -ne 'fm_menu' -and $_.Key -eq $menu[0].Key }).Count)) {
      throw 'Сначала назначь другую клавишу для меню FakeDemo'
    }
    foreach ($b in $binds) { $o[$b.Cmd] = [string]$b.Key }
    New-Item -ItemType Directory -Force $Data | Out-Null
    Write-Whole $KeysFile (ConvertTo-Json $o)
  } finally {
    if ($locked) { $gate.ReleaseMutex() }
    $gate.Dispose()
  }
}

# every key fake mode binds: the actions' and the menu digits
function Fake-Keys { @(Key-Binds | Where-Object Key | ForEach-Object Key) + @(1..9 | ForEach-Object { "$_" }) }

# last.log and netcon.log are read every second by the launcher and hudcam while being written: Add-Content /
# Get-Content lock each other out ("used by another process", measured: most tries fail under load), so both
# sides open them shared. A log line that still cannot go in is dropped: it never stops the work
function Append-Shared([string]$file, [string]$text) {
  $b = [Text.Encoding]::UTF8.GetBytes($text)
  for ($i = 0; $i -lt 100; $i++) {   # up to ~2 s
    try {
      # AppendData: Windows puts each write at the end itself, two writers (play + previews) do not overwrite each other
      $fs = New-Object IO.FileStream($file, [IO.FileMode]::Append, [Security.AccessControl.FileSystemRights]::AppendData, [IO.FileShare]'ReadWrite, Delete', 4096, [IO.FileOptions]::None)
      try { $fs.Write($b, 0, $b.Length) } finally { $fs.Close() }
      return
    } catch { [Threading.Thread]::Sleep(20) }
  }
}
function Read-Shared([string]$file) {
  try {
    $r = New-Object IO.StreamReader((New-Object IO.FileStream($file, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]'ReadWrite, Delete')), [Text.Encoding]::UTF8)
    try { $r.ReadToEnd() } finally { $r.Close() }
  } catch { "" }
}
function Log-Lines { @((Read-Shared $LogFile) -split "\r?\n" | Where-Object { $_ }) }

function Hide-NetconSecret([string]$text) {
  $text -replace '(?im)(-netconpassword[ \t]+|^[ \t]*PASS[ \t]+)(?:"(?:\\.|[^"\\\r\n])*"|[^\s]+)', '$1[redacted]'
}
function Log([string]$m) {
  $m = Hide-NetconSecret $m
  Write-Host $m
  New-Item -ItemType Directory -Force $Data | Out-Null
  Append-Shared $LogFile "$(Get-Date -Format 'HH:mm:ss') $m`r`n"
}

# a file can stay open a moment after its program is gone (crash dump, antivirus, Steam Cloud sync) or while
# another of our processes writes it: wait and repeat. Only for steps that are safe to run again
function Retry-Io([scriptblock]$b, [int]$tries = 30, [int]$ms = 2000) {
  for ($try = 1; ; $try++) {
    try { return (& $b) } catch {
      $x = $_.Exception   # a .NET call ([IO.File]::...) comes wrapped in MethodInvocationException
      while ($x -is [Management.Automation.MethodInvocationException] -and $x.InnerException) { $x = $x.InnerException }
      if (-not ($x -is [IO.IOException] -or $x -is [UnauthorizedAccessException]) -or $try -ge $tries) { throw }
      if ($try -eq 1 -and $ms -ge 1000) { Log "a file is in use, waiting for it: $($x.Message)" }
      Start-Sleep -Milliseconds $ms
    }
  }
}

# whole file or nothing: a reader at the same moment gets the old text, never half of the new one
function Write-Whole([string]$file, [string]$text) {
  $tmp = "$file.tmp"
  [IO.File]::WriteAllText($tmp, $text, (New-Object Text.UTF8Encoding $false))
  Retry-Io { if (Test-Path -LiteralPath $file) { [IO.File]::Replace($tmp, $file, [NullString]::Value) } else { [IO.File]::Move($tmp, $file) } } 25 200
}

# ---------------- settings ----------------

function Default-Settings {
  [pscustomobject]@{
    Cs2Path       = ""        # ...\Counter-Strike Global Offensive
    SteamAccount  = ""        # userdata folder id (account id); empty = the one logged in to Steam (Pick-Account)
    Plugins       = $true     # FakeMimic + CS2-Bot-Controller (needs -insecure)
    FakeDirector  = $true     # take log add-on for FakeMimic
    FakeWallhack  = $true     # bots and paths through walls add-on
    ExecFd        = $true     # +exec fd on start (the game stays in the main menu)
    Hlae          = $false    # start CS2 through HLAE (always with -insecure): demos play with mirv_streams
    HlaePath      = ""        # HLAE.exe chosen in the launcher; empty = found by itself (Find-Hlae)
    HlaeRecDir    = ""        # where mirv_streams writes (V3 config); empty = Hlae-RecDir's default
    Mods          = ""        # workshop item ids mounted for the session (not maps: weapons, models), comma separated
    MapKind       = ""        # map to load right away: "" = main menu, "official", "workshop"
    MapId         = ""        # official: map name; workshop: item id
    MapTitle      = ""
    LaunchOptions = "-novid"
    NetconPort    = 0         # 0 = off; HLAE tools use 2121
    NetconPassword = ""
  }
}

function Load-Settings {
  $s = Default-Settings
  if (Test-Path -LiteralPath $SettingsFile) {
    $raw = Retry-Io { [IO.File]::ReadAllText($SettingsFile, [Text.Encoding]::UTF8) } 25 200
    $bad = New-Object 'System.Collections.Generic.List[string]'
    $saved = $null
    try {
      if (-not $raw.TrimStart().StartsWith('{')) { throw 'settings must be an object' }
      $saved = $raw | ConvertFrom-Json -ErrorAction Stop
    } catch { $bad.Add('JSON') }
    if ($saved) {
      foreach ($p in $saved.PSObject.Properties) {
        $dst = $s.PSObject.Properties[$p.Name]
        if (-not $dst) { continue }
        $v = $p.Value
        $ok = if ($dst.Value -is [bool]) { $v -is [bool] }
              elseif ($dst.Name -eq 'NetconPort') { ($v -is [int] -or $v -is [long]) -and $v -ge 0 -and $v -le 65535 }
              else { $v -is [string] -and $v.IndexOf([char]0) -lt 0 }
        if ($ok) { $s.($dst.Name) = $v } else { $bad.Add($dst.Name) }
      }
    }
    if ($bad.Count) {
      $copy = Join-Path $Data 'settings.broken.json'
      if (Test-Path -LiteralPath $copy) {
        if ([IO.File]::ReadAllText($copy, [Text.Encoding]::UTF8) -cne $raw) {
          $copy = Join-Path $Data ('settings.broken-' + [guid]::NewGuid().ToString('N') + '.json')
          [IO.File]::Copy($SettingsFile, $copy)
        }
      } else { [IO.File]::Copy($SettingsFile, $copy) }
      Log "WARNING invalid settings fields ($($bad -join ', ')); originals kept in $(Split-Path -Leaf $copy)"
    }
  }
  $validGame = try {
    $s.Cs2Path -and (Test-Path -LiteralPath ([IO.Path]::Combine($s.Cs2Path, 'game\csgo\gameinfo.gi')) -PathType Leaf)
  } catch { $false }
  if (-not $validGame) { $s.Cs2Path = [string](Find-Cs2) }
  $s
}

function Save-Settings($s) {
  New-Item -ItemType Directory -Force $Data | Out-Null
  Write-Whole $SettingsFile ($s | ConvertTo-Json)
}

# ---------------- Steam / CS2 ----------------

function Steam-Path {
  try { $p = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction Stop).SteamPath } catch { $p = $null }
  if ($p -and (Test-Path $p)) { return [IO.Path]::GetFullPath($p) }
  "C:\Program Files (x86)\Steam"
}

# every Steam library from libraryfolders.vdf, then the usual default
function Find-Cs2 {
  $steam = Steam-Path
  $libs = @($steam)
  $vdf = Join-Path $steam "steamapps\libraryfolders.vdf"
  if (Test-Path $vdf) {
    $libs += Select-String -Path $vdf -Pattern '"path"\s+"([^"]+)"' | ForEach-Object { $_.Matches[0].Groups[1].Value -replace '\\\\', '\' }
  }
  # [IO.Path]::Combine, not Join-Path: a library on a drive that is not there (unplugged disk, old entry)
  # made Join-Path throw "drive D does not exist" and the launcher stopped on its first start
  foreach ($l in $libs) {
    # the folder name Steam uses is in the app manifest (it is not always the usual one: a friend's was
    # "Counter-Strike Global Offensive 730")
    $dirs = @("Counter-Strike Global Offensive")
    $acf = [IO.Path]::Combine($l, "steamapps\appmanifest_730.acf")
    try {
      if (Test-Path $acf) { $m = Select-String -Path $acf -Pattern '"installdir"\s+"([^"]+)"' | Select-Object -First 1; if ($m) { $dirs = @($m.Matches[0].Groups[1].Value) + $dirs } }
    } catch { }
    foreach ($d in $dirs) {
      $c = [IO.Path]::Combine($l, "steamapps\common\$d")
      if (Test-Path ([IO.Path]::Combine($c, "game\csgo\gameinfo.gi"))) { return $c }
    }
  }
  ""
}

# Steam accounts that have CS2 binds: @{ Id = account id; SteamId64; Name }
function Steam-Accounts {
  $steam = Steam-Path
  $names = @{}
  $login = Join-Path $steam "config\loginusers.vdf"
  if (Test-Path $login) {
    $id = $null
    foreach ($l in Get-Content $login -Encoding UTF8) {
      if ($l -match '^\s*"(7656\d{13})"\s*$') { $id = $Matches[1] }
      elseif ($id -and $l -match '"PersonaName"\s+"([^"]*)"') { $names[$id] = $Matches[1] }
    }
  }
  Get-ChildItem (Join-Path $steam "userdata\*\730\local\cfg\cs2_user_keys_0_slot0.vcfg") -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | ForEach-Object {
      $acc = $_.Directory.Parent.Parent.Parent.Name
      $sid = ([UInt64]76561197960265728 + [UInt64]$acc).ToString()
      [pscustomobject]@{ Id = $acc; SteamId64 = $sid; Name = $(if ($names[$sid]) { $names[$sid] } else { $acc }); Keys = $_.FullName }
    }
}

# Whose binds: the account chosen in the launcher, else the one logged in to Steam now (so on another
# person's PC, or after switching Steam accounts, it is that person's), else Steam's most recent login,
# else the CS2 profile written last
function Pick-Account($s) {
  $all = @(Steam-Accounts)
  if (-not $all) { throw "no CS2 binds found under $(Steam-Path)\userdata: start CS2 once normally" }
  $a = $all | Where-Object Id -eq $s.SteamAccount | Select-Object -First 1
  if ($a) { return $a }
  if ($s.SteamAccount) { throw "selected Steam account not found; choose an existing profile or Automatic" }
  $active = [string](Get-ItemProperty "HKCU:\Software\Valve\Steam\ActiveProcess" -ErrorAction SilentlyContinue).ActiveUser
  $a = $all | Where-Object { $active -and $active -ne "0" -and $_.Id -eq $active } | Select-Object -First 1
  if ($a) { return $a }
  $recent = Steam-RecentLogin
  $a = $all | Where-Object { $recent -and $_.SteamId64 -eq $recent } | Select-Object -First 1
  if ($a) { $a } else { $all[0] }
}

# SteamID64 of the latest login in loginusers.vdf (MostRecent where Steam still writes it, else the
# newest timestamp), or $null
function Steam-RecentLogin {
  $login = Join-Path (Steam-Path) "config\loginusers.vdf"
  if (-not (Test-Path $login)) { return $null }
  $id = $null; $best = $null; $bestTime = -1
  foreach ($l in Get-Content $login -Encoding UTF8) {
    if ($l -match '^\s*"(7656\d{13})"\s*$') { $id = $Matches[1] }
    elseif ($id -and $l -match '"MostRecent"\s+"1"') { return $id }
    elseif ($id -and $l -match '"timestamp"\s+"(\d+)"' -and [long]$Matches[1] -gt $bestTime) { $bestTime = [long]$Matches[1]; $best = $id }
  }
  $best
}

function Csgo($s) {
  if (-not $s.Cs2Path) { throw "CS2 folder not found: set it in the launcher (settings.json Cs2Path)" }
  Join-Path $s.Cs2Path "game\csgo"
}

function Cs2-Running { [bool](Get-Process cs2 -ErrorAction SilentlyContinue) }

function Need-Closed { if (Cs2-Running) { throw "close CS2 first" } }

# ---------------- configs ----------------

# ---------------- your own configs ----------------
# Documents\FakeDemo\configs\*.cfg run from H > Configs, configs\auto\*.cfg right after the fake binds (by
# name). Anything may be in them, so on the way into the game (cfg\fdc\) the lines that would break FakeDemo
# or the game are turned into comments: our aliases redefined, quit / exit, writing the config. An exec of
# another of your configs is pointed at its copy. Returns the cvars they touch, for fd_unfake.
$UserCfgBad = '(^|;)\s*(quit|exit|host_writeconfig\w*)(\s|;|$)|\balias\s+"?(fake|unfake|fdhelp|fdserver|fd_\w*|fm_\w*|fw_\w*)"?(\s|$)'

function Ensure-UserCfgDir {
  New-Item -ItemType Directory -Force (Join-Path $UserCfgDir "auto") | Out-Null
  $readme = Join-Path $UserCfgDir "README.txt"
  if (-not (Test-Path $readme)) {
    Set-Content $readme -Encoding UTF8 -Value @(
      "Fake-конфиги (свои конфиги для fake-режима):",
      "  configs\*.cfg       - запускаются из меню H > Configs",
      "  configs\auto\*.cfg  - запускаются сами при входе в fake-режим, по порядку имён (01_..., 02_...)",
      "Бинды и настройки из них откатываются командой unfake и при выходе из игры.",
      "Строки, которые ломают FakeDemo (quit, exit, переопределение fake/unfake/fd_...), отключаются.")
  }
}


# Static preflight of the staged CFG copies. It does not execute game commands.
function Split-FdCfgCommands([string]$text) {
  $quoted = $false
  $start = 0
  for ($i = 0; $i -lt $text.Length; $i++) {
    $ch = $text[$i]
    if ($ch -eq '"' -and ($i -eq 0 -or $text[$i - 1] -ne '\')) { $quoted = -not $quoted }
    if ($quoted) { continue }
    if ($ch -eq '/' -and $i + 1 -lt $text.Length -and $text[$i + 1] -eq '/') {
      $text.Substring($start, $i - $start).Trim()
      while ($i -lt $text.Length -and $text[$i] -ne [char]10) { $i++ }
      $start = $i + 1
    } elseif ($ch -eq ';' -or $ch -eq [char]10) {
      $text.Substring($start, $i - $start).Trim()
      $start = $i + 1
    }
  }
  if ($quoted) { throw "unterminated quoted command" }
  if ($start -lt $text.Length) { $text.Substring($start).Trim() }
}

# Restrict recognized recovery and menu keys to known CS2 key names; never interpolate arbitrary CFG text.
$FdMenuKeyPattern = '^(?:[a-z0-9.,/=\[\]\x27\x5c\x60-]|F(?:[1-9]|1[0-2])|MOUSE[1-5]|MWHEEL(?:UP|DOWN)|INS|DEL|HOME|END|PGUP|PGDN|TAB|SPACE|ENTER|BACKSPACE|CAPSLOCK|PAUSE|SEMICOLON|(?:L|R)?(?:SHIFT|CTRL|ALT)|(?:UP|DOWN|LEFT|RIGHT)ARROW|KP_[A-Z0-9_]+)$'

function Read-FdCfgEffect([string]$name, $files, $aliases, $knownAliases, $changes, $walk) {
  if (-not $files.ContainsKey($name)) { throw "external or missing exec: $name" }
  if ($walk.Stack.ContainsKey($name) -or $walk.Stack.Count -ge 16) { throw "recursive or deep exec: $name" }
  $walk.Stack[$name] = $true
  try {
    Add-FdCfgCommands $files[$name] $files $aliases $knownAliases $changes $walk 0
  } finally { $walk.Stack.Remove($name) }
}

function Add-FdCfgCommands([string]$text, $files, $aliases, $knownAliases, $changes, $walk, [int]$depth) {
  if ($depth -ge 16) { throw "recursive or deep alias" }
  foreach ($line in (Split-FdCfgCommands $text)) {
    if (-not $line) { continue }
    $walk.Count++
    if ($walk.Count -gt 10000) { throw "too many expanded commands" }
    if ($line -match '^alias\s+"?([A-Za-z0-9_+-]+)"?\s+"(.*)"$') {
      $aliases[$Matches[1]] = $Matches[2]
    } elseif ($line -match '^exec(?:ifexists)?\s+"?([A-Za-z0-9_/-]+)(?:\.cfg)?"?$') {
      Read-FdCfgEffect ($Matches[1] -replace '^fdc/', '') $files $aliases $knownAliases $changes $walk
    } elseif ($line -match '^(?:unbindall|exec(?:ifexists|async)?|bindtoggle|key_updatelayout|key_binddefaults|host_readconfig)(?:\s|$)') {
      throw "unverified binding command: $($line.Split(' ')[0])"
    } elseif ($line -match '^bind\s+(?:"([^"]+)"|(\S+))\s+(.+)$') {
      $key = $Matches[1] + $Matches[2]; $action = $Matches[3].Trim().Trim('"').Trim()
      $isMenu = $action -eq 'fm_menu'
      if ($isMenu -and $key -notmatch $FdMenuKeyPattern) { throw "unrecognized menu key: $key" }
      if ($key -in 'ESC','ESCAPE' -and $action -notin 'cancelselect','gameui_activate') { throw 'would replace Escape' }
      $changes[$key] = $isMenu
    } elseif ($line -match '^unbind\s+(?:"([^"]+)"|(\S+))$') {
      $key = $Matches[1] + $Matches[2]
      if ($key -in 'ESC','ESCAPE') { throw 'would remove Escape' }
      $changes[$key] = $false
    } elseif ($line -match '^([A-Za-z0-9_+-]+)(?:\s|$)') {
      $alias = $Matches[1]
      if ($aliases.ContainsKey($alias)) {
        Add-FdCfgCommands $aliases[$alias] $files $aliases $knownAliases $changes $walk ($depth + 1)
      } elseif ($knownAliases.ContainsKey($alias)) {
        throw "alias depends on a different cfg: $alias"
      }
    }
  }
}

function Write-FdCfgPreflight([string]$dst, [string[]]$run) {
  $files = @{}; $knownAliases = @{}
  $menuKey = [string](@(Key-Binds | Where-Object Cmd -eq 'fm_menu' | Select-Object -First 1).Key)
  $hasMenu = $menuKey -match $FdMenuKeyPattern
  $suggestion = if ($hasMenu) { $menuKey } else { 'h' }
  foreach ($f in (Get-ChildItem -LiteralPath $dst -Filter *.cfg -File -Recurse)) {
    $key = ($f.FullName.Substring($dst.Length + 1) -replace '\\','/') -replace '\.cfg$',''
    $text = [IO.File]::ReadAllText($f.FullName)
    $files[$key] = $text
    foreach ($m in [regex]::Matches($text, '(?im)^\s*alias\s+"?([A-Za-z0-9_+-]+)')) { $knownAliases[$m.Groups[1].Value] = $true }
  }
  $effects = @{}
  foreach ($name in $files.Keys) {
    $changes = @{}; $reason = ''
    try {
      Read-FdCfgEffect $name $files @{} $knownAliases $changes @{ Stack = @{}; Count = 0 }
    } catch { $reason = $_.Exception.Message }
    $effects[$name] = @{ Changes = $changes; Reason = $reason }
  }

  $report = [ordered]@{}; $autoKeys = @{}; $held = @{}
  if ($hasMenu) { $autoKeys[$menuKey] = $true }
  $allowed = New-Object 'System.Collections.Generic.List[string]'
  foreach ($command in $run) {
    $name = $command.Substring('exec fdc/'.Length)
    $effect = $effects[$name]
    $after = $autoKeys.Clone()
    foreach ($k in $effect.Changes.Keys) {
      if ($effect.Changes[$k]) { $after[$k] = $true } else { $after.Remove($k) }
    }
    if ($effect.Reason -or -not $after.Count) { $held[$name] = $true; continue }
    $autoKeys = $after
    $allowed.Add($command)
  }
  $report['_initial'] = [ordered]@{ menu = (@($autoKeys.Keys | Sort-Object) -join ', '); recovery = $suggestion }
  foreach ($name in ($files.Keys | Sort-Object)) {
    $effect = $effects[$name]; $changes = $effect.Changes
    $menu = @($changes.Keys | Where-Object { $changes[$_] } | Sort-Object)
    $removed = @($changes.Keys | Where-Object { -not $changes[$_] } | Sort-Object)
    $lost = @($autoKeys.Keys | Where-Object { $changes.ContainsKey($_) -and -not $changes[$_] } | Sort-Object)
    $status = if ($effect.Reason) { 'unknown' } elseif (-not $menu.Count -and $lost.Count -eq $autoKeys.Count) { 'repair' } else { 'ok' }
    $report[$name] = [ordered]@{
      status = $status; reason = $effect.Reason; removed = ($removed -join ', '); menu = ($menu -join ', ')
      recovery = $suggestion; autoSkipped = $held.ContainsKey($name)
    }
  }
  # Deferred exec in a bind/alias must not re-enter a held CFG without review.
  # Work only on generated copies; keep all other commands in the binding intact.
  foreach ($name in $files.Keys) {
    $text = $files[$name]
    $routed = $text
    if ($text -match '(?i)\bexec(?:ifexists)?[ \t]+fdc/') {
      # Each match is one whole command outside quotes, an inline comment, or
      # a separator. Preserve all bytes except the guarded subcommand text.
      $routed = [regex]::Replace($text, '(?m)//[^\r\n]*|[;\r\n]|(?:"(?:\\[^\r\n]|[^"\\\r\n])*"|/(?!/)|[^/;"\r\n])+', {
        param($segment)
        [regex]::Replace($segment.Value, '(?i)^([ \t]*(?:bind|alias)[ \t]+(?:"[^"\r\n]+"|[^\s"]+)[ \t]+")((?:\\.|[^"\\\r\n])*)(")', {
          param($line)
          $body = [regex]::Replace($line.Groups[2].Value, '(?i)(^|;)([ \t]*)exec(?:ifexists)?[ \t]+fdc/((?:auto/)?[A-Za-z0-9_-]+)(?=[ \t]*(?:;|$))', {
            param($call)
            $target = $call.Groups[3].Value.ToLowerInvariant()
            $entry = $report[$target]
            if ($entry) { return "$($call.Groups[1].Value)$($call.Groups[2].Value)fm_cfg_review $target" }
            $call.Value
          })
          $line.Groups[1].Value + $body + $line.Groups[3].Value
        })
      })
    }
    if ($routed -cne $text) {
      [IO.File]::WriteAllText((Join-Path $dst "$name.cfg"), $routed, (New-Object Text.UTF8Encoding $false))
    }
    if ($report[$name].status -ne 'unknown' -and -not $report[$name].menu -and ($report[$name].removed -or -not $hasMenu)) {
      # A command sent next to exec may run before the queued CFG. Keep the
      # recovery bind as the last command inside the confirmed CFG itself.
      $recover = Join-Path $dst "__fd_recover/$name.cfg"
      [void][IO.Directory]::CreateDirectory((Split-Path -Parent $recover))
      $last = 'bind "{0}" "fm_menu"' -f $report[$name].recovery
      [IO.File]::WriteAllText($recover, $routed + [Environment]::NewLine + $last + [Environment]::NewLine, (New-Object Text.UTF8Encoding $false))
    }
  }
  [IO.File]::WriteAllText((Join-Path $dst '_fakedemo-bindings.json'), (ConvertTo-Json -InputObject $report -Depth 5), (New-Object Text.UTF8Encoding $false))
  $allowed.ToArray()
}

function Install-UserCfgs([string]$cfg) {
  Ensure-UserCfgDir
  Install-OwnCfgDir $UserCfgDir $cfg "fdc" $UserCfgBad "fd_own.cfg"
}

# HLAE configs: Documents\FakeDemo\configs\hlae, into cfg\fdh\ when the game starts through HLAE. auto\*.cfg run in
# every demo after V3 (fd_v3.js), the others by 'exec fdh/<name>'. Their .js scripts and .xml campaths go along:
# a 'mirv_script_load' or '... load' of one of them is pointed at its copy (HLAE wants a full path, a short
# name was looked up in game\bin\win64). What they change goes back after the demo (reset -> fd_unfake)
$HlaeCfgDir = Join-Path $UserCfgDir "hlae"
$HlaeCfgBad = $UserCfgBad.Replace('(fake|unfake|', '(fe|reset|fake|unfake|')

function Ensure-HlaeCfgDir {
  New-Item -ItemType Directory -Force (Join-Path $HlaeCfgDir "auto") | Out-Null
  $readme = Join-Path $HlaeCfgDir "README.txt"
  if (-not (Test-Path $readme)) {
    Set-Content $readme -Encoding UTF8 -Value @(
      "HLAE-конфиги (свои конфиги для эдитинга, только при запуске через HLAE, в демке):",
      "  hlae\*.cfg       - запуск в консоли: exec fdh/<имя> (список печатается в начале демки)",
      "  hlae\auto\*.cfg  - запускаются сами в каждой демке после V3, по порядку имён (01_..., 02_...)",
      "  hlae\*.js, *.xml - скрипты HLAE и пути камеры: mirv_script_load x.js / mirv_campath load x.xml",
      "                     в своих конфигах находят их здесь сами",
      "ВНИМАНИЕ: .js - это код, который выполняется внутри игры. Не ставь скрипты от незнакомых людей.",
      "Бинды и настройки из конфигов откатываются после демки (reset) и при выходе из игры.",
      "Строки, которые ломают FakeDemo или V3 (quit, exit, переопределение fe/reset/fake/fd_...), отключаются.")
  }
}

function Install-HlaeCfgs([string]$cfg) {
  Ensure-HlaeCfgDir
  $assets = @(Get-ChildItem $HlaeCfgDir -File | Where-Object { $_.Extension -in ".js", ".xml" })
  $js = @($assets | Where-Object Extension -eq ".js")
  if ($js.Count) { Log "WARNING your HLAE configs bring $($js.Count) script(s) that run inside the game: $(($js | ForEach-Object Name) -join ', ')" }
  Install-OwnCfgDir $HlaeCfgDir $cfg "fdh" $HlaeCfgBad "fd_hlae_own.cfg" $assets
}

# one folder of your configs into cfg\<sub>\ (see above), the list to run on their own into $runFile.
# Returns the commands and cvars they use
function Install-OwnCfgDir([string]$src, [string]$cfg, [string]$sub, [string]$bad, [string]$runFile, $assets = @()) {
  $auto = Join-Path $src "auto"
  $dst = Join-Path $cfg $sub
  if (Test-Path $dst) { Remove-Item $dst -Recurse -Force }
  New-Item -ItemType Directory -Force (Join-Path $dst "auto") | Out-Null
  $files = @(Get-ChildItem $src -File -Filter *.cfg | ForEach-Object { @{ F = $_; Sub = "" } }) +
           @(Get-ChildItem $auto -File -Filter *.cfg | Sort-Object Name | ForEach-Object { @{ F = $_; Sub = "auto/" } })
  $put = @{}
  foreach ($a in $assets) { Copy-Item $a.FullName (Join-Path $dst $a.Name) -Force; $put[$a.Name.ToLower()] = Join-Path $dst $a.Name }
  $name = @{}
  # the game's exec takes plain names: other letters become _ plus a short hash, so two names never meet
  $md5 = [Security.Cryptography.MD5]::Create()
  foreach ($x in $files) {
    $b = $x.F.BaseName; $safe = $b -replace '[^A-Za-z0-9_-]', '_'
    if ($safe -ne $b) { $safe += "_" + [BitConverter]::ToString($md5.ComputeHash([Text.Encoding]::UTF8.GetBytes($b))).Replace("-", "").Substring(0, 6).ToLower() }
    $name[$b.ToLower()] = $x.Sub + $safe
  }
  $tokens = @{}; $run = @(); $off = 0
  foreach ($x in $files) {
    $out = foreach ($l in [IO.File]::ReadAllLines($x.F.FullName)) {
      $l = $l.TrimStart([char]0xFEFF)
      if ($l -match $bad) { $off++; Log "WARNING $($x.F.Name): line turned off: $l"; "// [FakeDemo] off: $l"; continue }
      # exec of another of your configs -> its copy
      # (a quoted name may have spaces)
      $l = [regex]::Replace($l, '\bexec\s+(?:"([^";]+?)(?:\.cfg)?"|([^";\s]+?)(?:\.cfg)?)(?=\s|;|$)', {
        param($m) $t = $name[($m.Groups[1].Value + $m.Groups[2].Value).ToLower()]; if ($t) { "exec $sub/$t" } else { $m.Value } })
      # loading a script / campath of the folder -> its copy, by full path. Only loads: a save keeps going where
      # it went (cfg\fdh\ is made new on every start)
      if ($sub -eq "fdh") {
        $l = [regex]::Replace($l, '\b(mirv_script_load|load)\s+"?([^";]*?([^\\/";\s]+\.(js|xml)))"?(?=\s*(;|$|//))', {
          param($m) $p = $put[$m.Groups[3].Value.ToLower()]
          if ($p) { return "$($m.Groups[1].Value) `"$p`"" }
          if ($m.Groups[1].Value -eq "mirv_script_load") { Log "WARNING $($x.F.Name): loads a script that is not in your HLAE folder: $($m.Groups[2].Value)" }
          $m.Value })
      }
      foreach ($seg in ($l -replace '//.*$', '') -split ';') {
        $w = @($seg.Trim() -split '\s+' | ForEach-Object { $_.Trim('"') } | Where-Object { $_ })
        if ($w.Count -eq 0) { continue }
        $tokens[$w[0].ToLower()] = 1
        if ($w.Count -gt 1 -and $w[0] -in "toggle", "incrementvar", "multvar") { $tokens[$w[1].ToLower()] = 1 }
      }
      $l
    }
    [IO.File]::WriteAllLines((Join-Path $dst "$($name[$x.F.BaseName.ToLower()]).cfg"), [string[]]@($out), (New-Object Text.UTF8Encoding $false))
    if ($x.Sub) { $run += "exec $sub/$($name[$x.F.BaseName.ToLower()])" }
  }
  # the HLAE ones are typed in the demo console: say which there are (with your name when it was changed)
  $by = @($files | Where-Object { -not $_.Sub } | ForEach-Object {
    $n = $name[$_.F.BaseName.ToLower()]
    # echo without quotes (the game prints them): nothing in the line may end the command
    "echo - exec $sub/$n$(if ($n -ne $_.F.BaseName) { "   ($($_.F.BaseName -replace '[";]', ''))" })" })
  if ($sub -eq "fdh" -and $by.Count) { $run += @("echo [FakeDemo] your HLAE configs:") + $by }
  if ($sub -eq "fdc") { $run = @(Write-FdCfgPreflight $dst ([string[]]$run)) }
  [IO.File]::WriteAllLines((Join-Path $cfg $runFile), [string[]](@("// $runFile - generated by FakeDemo: your configs from $(Split-Path $src -Leaf)\auto") + $run), (New-Object Text.UTF8Encoding $false))
  if ($files.Count) { Log "your configs ($sub): $($files.Count) installed ($(@($files | Where-Object Sub).Count) run on their own), $off line(s) turned off" }
  @($tokens.Keys)
}

# fd_unfake.cfg: all your binds back (unbindall first: a config of yours may bind anything), and the saved
# settings your own configs change back to their values (only saved ones reach the Steam profile)
function Build-Unfake($s, [string]$target, [string[]]$touched = @(), $Account) {
  $acc = if ($Account) { $Account } else { Pick-Account $s }
  $snapshot = Join-Path $Data "backup\keys_$($acc.Id).vcfg"
  $src = $acc.Keys
  # CS2 writes binds to the profile on its own (ESC menu), so after a fake session it may hold fd_ binds
  if (Select-String -Path $src -Pattern '"[+-]?fd_|"fm_|"fw_' -Quiet) {
    if (-not (Test-Path $snapshot)) { throw "your Steam binds contain fake binds and there is no clean copy: type 'unfake' in game, close CS2, try again" }
    $src = $snapshot
  } else {
    New-Item -ItemType Directory -Force (Split-Path $snapshot) | Out-Null
    Copy-Item $acc.Keys $snapshot -Force
  }
  $own = @{}
  foreach ($l in Get-Content $src) { if ($l -match '^\s*"([^"]+)"\s+"([^"]*)"\s*$') { $own[$Matches[1]] = $Matches[2] } }
  $out = @("// fd_unfake.cfg - generated by FakeDemo $Version from the Steam binds of account $($acc.Id)",
           "// puts all your normal binds back", "unbindall")
  foreach ($k in $own.Keys | Sort-Object) {
    $v = $own[$k]
    if ($v -and $v -ne "<unbound>") { $out += "bind `"$k`" `"$v`"" }
  }
  # your settings the own configs change: from a copy taken before the game starts (CS2 closed)
  if ($touched.Count) {
    $saved = @{}
    foreach ($f in "cs2_user_convars_0_slot0.vcfg", "cs2_machine_convars.vcfg") {
      $p = Join-Path (Split-Path $acc.Keys) $f
      $copy = Join-Path $Data "backup\$($acc.Id)_$f"
      if (-not (Cs2-Running) -and (Test-Path $p)) { Copy-Item $p $copy -Force }
      if (Test-Path $copy) { foreach ($l in Get-Content $copy) { if ($l -match '^\s*"([^"]+)"\s+"([^"]*)"\s*$') { $saved[$Matches[1].ToLower()] = $Matches[2] } } }
    }
    foreach ($c in $touched | Sort-Object) { if ($saved.ContainsKey($c)) { $out += "$c `"$($saved[$c])`"" } }
  }
  $out += "host_timescale 1", "firstperson; noclip 0; buddha 0; fm_god 0; fov_cs_debug 0; r_drawviewmodel 1; cl_drawhud 1",
          "game_type 0", "game_mode 0", "echo normal binds restored"
  Set-Content -Path $target -Value $out -Encoding ASCII
}

# CS2 saves every bind into the Steam profile by itself, so a session that ends without 'unfake' leaves
# fd_ / fm_ binds there and those keys do nothing in a normal game. With CS2 closed they go back to the
# clean copy Build-Unfake keeps (unbound when the key had nothing); the file before is kept in backup\
# a bound command of fake mode (fd_ fm_ fw_) or of V3 (mirv_ and its own aliases): left by a session
# or a demo that ended without unfake / reset
$SessionBindRx = '(^|[^a-z])[+-]?(fd_|fm_|fw_)|(^|[; ])mirv_|^\+v3shift$|^ac(_| |$)|^\+?(recF[1-4]|playback[A-Za-z]+|campathPlayback|hideCampath|localMouseAxis|demoui|speed_(in|de)crease|resetkf|f3s|b3|blur|dof|hud|red|next_dof_state|prev_dof_state)(;|$)'
# only fake mode's own commands: nobody binds these outside FakeDemo. The V3 / mirv_ ones may be your own
# (HLAE in normal play): they go back only to what the clean copy has, never to unbound
$FakeBindRx = '(^|[^a-z])[+-]?(fd_|fm_|fw_)'
function Has-SessionBinds([string]$f, [string]$rx = $SessionBindRx) {
  foreach ($l in [IO.File]::ReadAllLines($f)) { if ($l -match '^\s*"[^"]+"\s+"([^"]*)"\s*$' -and $Matches[1] -match $rx) { return $true } }
  $false
}

function Restore-OwnKeys($s, [switch]$AfterSession, $Account) {
  if (Cs2-Running) { return }
  $acc = if ($Account) { $Account } else { try { Pick-Account $s } catch { if ($s.SteamAccount) { throw }; return } }
  # after a fake session the profile is the clean copy taken at its start: your own configs may bind keys
  # to anything (not fd_ ...), and a session that ended without unfake left those binds
  $snapshot = Join-Path $Data "backup\keys_$($acc.Id).vcfg"
  if ($AfterSession -and (Test-Path $snapshot) -and (Test-Path $acc.Keys) -and
      (Get-FileHash $snapshot).Hash -ne (Get-FileHash $acc.Keys).Hash -and
      -not (Has-SessionBinds $snapshot $FakeBindRx)) {
    Copy-Item $acc.Keys (Join-Path $Data "backup\keys_$($acc.Id)_with_fake_binds.vcfg") -Force
    Copy-Item $snapshot $acc.Keys -Force
    Log "your Steam binds: back to the copy taken before the game started"
    return
  }
  # only the local file: editing the Steam Cloud copy (remote\cs2_user_keys.vcfg) made Steam refuse to
  # sync it. The cloud copy stays clean because FakeMimic runs fd_unfake before the game quits
  # @( ) around the pipeline: one file left came out as a string, and $files[0] was its first letter
  # ("C" -> "cannot find path ...\FakeDemo\C", a friend's launcher stopped on Play)
  $files = @(@($acc.Keys) | Where-Object { (Test-Path $_) -and (Has-SessionBinds $_) })
  if (-not $files) { return }
  $hasCopy = Test-Path $snapshot
  $own = @{}
  if ($hasCopy) { foreach ($l in Get-Content $snapshot) { if ($l -match '^\s*"([^"]+)"\s+"([^"]*)"\s*$') { $own[$Matches[1].ToUpper()] = $Matches[2] } } }
  $n = 0
  $new = @{}
  foreach ($f in $files) {
    $out = foreach ($l in [IO.File]::ReadAllLines($f)) {
      $m = [regex]::Match($l, '^(\s*)"([^"]+)"(\s+)"([^"]*)"\s*$')
      if ($m.Success -and [regex]::IsMatch($m.Groups[4].Value, $SessionBindRx)) {
        $k = $m.Groups[2].Value; $cur = $m.Groups[4].Value
        $mine = $own[$k.ToUpper()]
        # fake mode's own: back to yours or unbound. A V3 / mirv_ one: back to the clean copy's, and kept when
        # there is no clean copy or the copy has the same (then it is yours: a friend's HLAE binds were
        # unbound on his first start)
        $v = if ([regex]::IsMatch($cur, $FakeBindRx)) { if ($mine) { $mine } else { "<unbound>" } }
             elseif ($hasCopy -and $mine -ne $cur -and -not [regex]::IsMatch([string]$mine, $SessionBindRx)) { if ($mine) { $mine } else { "<unbound>" } }
             else { $cur }
        if ($v -ne $cur) { $n++ }
        "$($m.Groups[1].Value)`"$k`"$($m.Groups[3].Value)`"$v`""
      } else { $l }
    }
    $new[$f] = $out
  }
  if (-not $n) { return }
  # backup\ is made by Build-Unfake: with fake binds left before any clean copy it was not there yet
  New-Item -ItemType Directory -Force (Split-Path $snapshot) | Out-Null
  Copy-Item $files[0] (Join-Path $Data "backup\keys_$($acc.Id)_with_fake_binds.vcfg") -Force
  foreach ($f in $files) { [IO.File]::WriteAllLines($f, [string[]]$new[$f], (New-Object Text.UTF8Encoding $false)) }
  Log "your Steam binds had $n fake binds left: put back to your own"
}

# The stock custom-mode entry point is not ours: keep its original bytes until
# the last FakeDemo session using this copy ends. Do not overwrite another edit.
function Custom-CfgState([string]$csgo) {
  $path = Join-Path $Data 'custom-cfg-lease.json'
  if (-not (Test-Path -LiteralPath $path)) { return }
  $j = Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
  if ($j.Schema -ne 1 -or $j.Game -isnot [string] -or $j.Game -ne [IO.Path]::GetFullPath($csgo) -or
      $j.Installed -notmatch '\A[0-9A-F]{64}\z' -or ($j.Before -isnot [string] -and $null -ne $j.Before)) {
    throw 'custom cfg recovery belongs to another CS2 folder or is unreadable; keep the recovery file'
  }
  $j
}

function Text-Digest([byte[]]$bytes) {
  $sha = [Security.Cryptography.SHA256]::Create()
  try { [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '') } finally { $sha.Dispose() }
}

function Set-CustomCfg([string]$csgo, [string]$text) {
  $f = Join-Path $csgo 'cfg\gamemode_custom_server.cfg'
  $bytes = [Text.Encoding]::UTF8.GetBytes($text)
  $lease = Custom-CfgState $csgo
  $digest = Text-Digest $bytes
  if ($lease) {
    if ($lease.Installed -eq $digest -and (Test-Path -LiteralPath $f) -and
        (Get-FileHash -LiteralPath $f).Hash -eq $digest) { return }
    Restore-CustomCfg $csgo
  }
  $before = $null
  if (Test-Path -LiteralPath $f) { $before = [Convert]::ToBase64String([IO.File]::ReadAllBytes($f)) }
  $null = New-Item -ItemType Directory -Force $Data
  Write-Whole (Join-Path $Data 'custom-cfg-lease.json') (ConvertTo-Json @{Schema=1; Game=[IO.Path]::GetFullPath($csgo); Before=$before; Installed=$digest})
  Write-Whole $f $text
}

function Restore-CustomCfg([string]$csgo) {
  $j = Custom-CfgState $csgo
  if (-not $j) { return }
  $f = Join-Path $csgo 'cfg\gamemode_custom_server.cfg'
  $exists = Test-Path -LiteralPath $f
  $current = if ($exists) { (Get-FileHash -LiteralPath $f).Hash }
  $original = if ($null -ne $j.Before) { ,([Convert]::FromBase64String($j.Before)) }
  $beforeHash = if ($null -ne $original) { Text-Digest $original }
  if ($current -eq $j.Installed) {
    if ($null -ne $original) {
      $temp = "$f.fakedemo-restore-$([guid]::NewGuid().ToString('N'))"
      try { [IO.File]::WriteAllBytes($temp, $original); [IO.File]::Replace($temp, $f, [NullString]::Value) }
      finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force } }
    } else { Remove-Item -LiteralPath $f -Force }
  } elseif ($current -ne $beforeHash) {
    throw 'custom mode config changed during FakeDemo; it was kept with the original in custom-cfg-lease.json'
  }
  Remove-Item -LiteralPath (Join-Path $Data 'custom-cfg-lease.json') -Force
}

function Install-Cfg($s, $Account) {
  $csgo = Csgo $s
  $null = Custom-CfgState $csgo
  $cfg = Join-Path $csgo "cfg"
  $binds = @(Key-Binds)
  $menu = @($binds | Where-Object Cmd -eq 'fm_menu')
  if ($menu.Count -and (-not $menu[0].Key -or @($binds | Where-Object { $_.Cmd -ne 'fm_menu' -and $_.Key -eq $menu[0].Key }).Count)) {
    throw 'В настройках нет отдельной клавиши для меню FakeDemo. Назначь её в разделе «Клавиши» и повтори запуск.'
  }
  foreach ($f in Get-ChildItem (Join-Path $Here "game\cfg\*.cfg")) {
    $text = [IO.File]::ReadAllText($f.FullName) -replace '\{\{VERSION\}\}', $Version
    # the key lines from the launcher's choice
    if ($f.Name -eq "fd_user.cfg") {
      $lines = foreach ($b in $binds | Where-Object Key) { "bind `"$($b.Key)`" `"$($b.Cmd)`"" }
      $text = $text.Replace("//{{BINDS}}", ($lines -join "`r`n"))
    }
    if ($f.Name -eq "fd_help.cfg") {
      $lines = foreach ($b in $binds | Where-Object Key) { "echo `"  $($b.Key.ToUpper().PadRight(11)) $($b.Help)`"" }
      $text = $text.Replace("//{{KEYS}}", ($lines -join "`r`n"))
    }
    if ($f.Name -eq "gamemode_custom_server.cfg") { Set-CustomCfg $csgo $text }
    else { [IO.File]::WriteAllText((Join-Path $cfg $f.Name), $text) }
  }
  Log "configs $Version copied to $cfg"
  try { Write-WsCfg $s $cfg } catch { Log "WARNING workshop map list not written: $($_.Exception.Message)" }
  # binds are not worth blocking the game for: the previous fd_unfake.cfg stays
  # The overlay temporarily disables audio muting while a real input owns focus.
  $touched = @("snd_mute_losefocus")
  try { $touched += @(Install-UserCfgs $cfg) } catch { Log "WARNING your configs not installed: $($_.Exception.Message)" }
  # V3 sets fps_max 120 for its playback speeds, and the game saves it: after the demo yours comes back
  if ($s.Hlae) {
    $touched += "fps_max"
    try { $touched += @(Install-HlaeCfgs $cfg) } catch { Log "WARNING your HLAE configs not installed: $($_.Exception.Message)" }
  }
  try { Build-Unfake $s (Join-Path $cfg "fd_unfake.cfg") $touched -Account $Account } catch { if ($Account) { throw }; Log "WARNING fd_unfake.cfg not rebuilt: $($_.Exception.Message)" }
  if ($s.Hlae) { try { Install-V3 $s $cfg } catch { Log "WARNING V3 not installed: $($_.Exception.Message)" } }
  # Watch (H > Demos, launcher) runs it before playdemo: V3 sets fps_max, which the game refuses inside a demo
  [IO.File]::WriteAllText((Join-Path $cfg "fd_watch.cfg"), $(if ($s.Hlae) { "exec v3`r`n" } else { "// not through HLAE: nothing before the demo`r`n" }))
}

# ---------------- V3 (editing config for HLAE) ----------------

# the V3 files go into the cfg root as they always were (they exec each other as v3_*); the ones written
# here are in $CfgFiles. Uninstall leaves V3 itself: it may have been there before FakeDemo
function Hlae-RecDir($s) {
  if ($s.HlaeRecDir) { return $s.HlaeRecDir }
  # mirv_streams gets the folder as a console line: a latin path is the safe one
  if ($Data -match '^[\x20-\x7E]+$') { Join-Path $Data "HLAE" } else { Join-Path $env:SystemDrive "FakeDemo HLAE" }
}

function Install-V3($s, [string]$cfg) {
  $userPresets = Join-Path $cfg 'v3_attach_user.cfg'
  $legacy = Join-Path $cfg 'v3_attach.cfg'
  $archive = Join-Path $Data 'v3-config-backups'
  # Back up changed installed files before replacing them. The digest makes repeated upgrades idempotent.
  $files = @(Get-ChildItem (Join-Path $Here "game\v3") -File -Include *.cfg, *.js -Recurse)
  foreach ($f in $files) {
    $dst = Join-Path $cfg $f.Name
    if ($f.Name -eq 'v3_user.cfg' -or -not [IO.File]::Exists($dst)) { continue }
    $digest = (Get-FileHash -LiteralPath $dst -Algorithm SHA256).Hash
    if ($digest -eq (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash) { continue }
    $null = [IO.Directory]::CreateDirectory($archive)
    $snapshot = Join-Path $archive "$($f.Name).$digest.bak"
    if (-not [IO.File]::Exists($snapshot)) { [IO.File]::Copy($dst, $snapshot, $false) }
    if ((Get-FileHash -LiteralPath $snapshot -Algorithm SHA256).Hash -ne $digest) { throw "V3: backup verification failed for $($f.Name)" }
    Log "V3: previous $($f.Name) saved to $snapshot"
  }
  if (-not [IO.File]::Exists($userPresets)) {
    $migrated = @()
    if ([IO.File]::Exists($legacy)) {
      # Migrate only literal ac_def declarations, not old commands or binds.
      $number = '[-+]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)'
      $preset = '^\s*(ac_def\s+[A-Za-z0-9_-]+\s+(?:eye|body|hand|handl|gun|nade|drop|c4|ent)\s+(?:auto|obj|level|flat|eye|vel)(?:\s+' + $number + '){9,10})\s*(?://.*)?$'
      $migrated = @([IO.File]::ReadAllLines($legacy) | ForEach-Object { if ($_ -match $preset) { $Matches[1] } })
    }
    $text = (@('// Personal camera presets. Paste the output of ac_print here.') + $migrated) -join "`r`n"
    Write-Whole $userPresets ($text + "`r`n")
    if ($migrated.Count) { Log "V3: migrated $($migrated.Count) camera preset(s) to $userPresets" }
  }
  foreach ($f in $files) {
    $dst = Join-Path $cfg $f.Name
    # the one file V3 says to edit: an existing one is yours (also an older V3 with its own folder in it)
    if ($f.Name -eq "v3_user.cfg" -and (Test-Path $dst)) {
      if (-not (Select-String -Path $dst -Pattern 'exec v3_path_rec' -Quiet)) { Log "v3_user.cfg is your own one: the recording folder is the one in it" }
      continue
    }
    Copy-Item $f.FullName $dst -Force
  }
  $rec = Hlae-RecDir $s
  New-Item -ItemType Directory -Force $rec | Out-Null
  $w = { param($name, $text) [IO.File]::WriteAllText((Join-Path $cfg $name), "$text`r`n") }
  & $w "v3_path_rec.cfg" "mirv_streams record name `"$rec`""
  # mirv_script_load wants a full path
  & $w "v3_path_js.cfg" "mirv_script_load `"$(Join-Path $cfg 'v3_attach.js')`""
  & $w "fd_hlae.cfg" "mirv_script_load `"$(Join-Path $cfg 'fd_v3.js')`""
  Log "V3 copied to $cfg, recordings go to $rec"
}

# ---------------- maps ----------------

# entries of one folder in a VPK directory: name -> @{ Arch; Offset; Length; Preload; DataStart }
# (only string compares in the loop: pak01 has ~140 000 entries)
function Vpk-Entries([string]$file, [string]$wantExt, [string]$wantPath) {
  $fs = [IO.File]::OpenRead($file)
  try {
    $br = New-Object IO.BinaryReader $fs
    if ($br.ReadUInt32() -ne 0x55AA1234) { return @{} }
    $ver = $br.ReadUInt32(); $size = $br.ReadUInt32()
    $head = 12
    if ($ver -eq 2) { [void]$br.ReadBytes(16); $head = 28 }
    $t = $br.ReadBytes($size)
  } finally { $fs.Dispose() }
  # tree: extension { path { name, 18-byte entry, preload bytes } }, every list ends with an empty string
  $u = [Text.Encoding]::UTF8; $found = @{}; $p = 0
  while ($true) {
    $e = [Array]::IndexOf($t, [byte]0, $p); $ext = $u.GetString($t, $p, $e - $p); $p = $e + 1
    if (-not $ext) { break }
    while ($true) {
      $e = [Array]::IndexOf($t, [byte]0, $p); $path = $u.GetString($t, $p, $e - $p); $p = $e + 1
      if (-not $path) { break }
      $take = $ext -eq $wantExt -and $path -eq $wantPath
      while ($true) {
        $e = [Array]::IndexOf($t, [byte]0, $p); $name = $u.GetString($t, $p, $e - $p); $p = $e + 1
        if (-not $name) { break }
        $pre = [BitConverter]::ToUInt16($t, $p + 4)
        if ($take) {
          $found[$name] = @{ Arch = [BitConverter]::ToUInt16($t, $p + 6); Offset = [BitConverter]::ToUInt32($t, $p + 8)
                             Length = [BitConverter]::ToUInt32($t, $p + 12); Preload = $t[($p + 18)..($p + 17 + $pre)]
                             DataStart = $head + $size }   # archive 0x7FFF = data right after the tree
          if ($pre -eq 0) { $found[$name].Preload = [byte[]]@() }
        }
        $p += 18 + $pre
      }
    }
  }
  $found
}

# the bytes of one entry from Vpk-Entries
function Vpk-Read([string]$dirFile, $entry) {
  $src = if ($entry.Arch -eq 0x7FFF) { $dirFile } else { $dirFile -replace '_dir\.vpk$', ('_{0:000}.vpk' -f $entry.Arch) }
  $off = if ($entry.Arch -eq 0x7FFF) { $entry.DataStart + $entry.Offset } else { $entry.Offset }
  $fs = [IO.File]::OpenRead($src)
  try {
    $buf = New-Object byte[] $entry.Length
    [void]$fs.Seek($off, "Begin"); [void]$fs.Read($buf, 0, $buf.Length)
  } finally { $fs.Dispose() }
  if (-not $entry.Preload.Count) { return ,$buf }
  # Array.Copy, not '+': PowerShell would build an object array of every byte
  $all = New-Object byte[] ($entry.Preload.Count + $buf.Length)
  [Array]::Copy([byte[]]$entry.Preload, $all, $entry.Preload.Count)
  [Array]::Copy($buf, 0, $all, $entry.Preload.Count, $buf.Length)
  ,$all
}

# ---------------- skins list ----------------
# skins.txt next to FakeMimic: what the skins menu offers, read out of the game's own files (pak01): weapon
# Gun pairs come from the case lists. Knife pairs come from shipped economy thumbnails and paint kit IDs,
# not a shared allowlist: two knives can use different paint kits for the same display name.
# KP: paint legacy name code knife preview-mask (light=1, medium=2, heavy=4).
# glove paint name start -> gloves
$GlovePaintOf = [ordered]@{ "bloodhound_hydra" = "studded_hydra_gloves"; "bloodhound" = "studded_bloodhound_gloves"; "operation10" = "studded_brokenfang_gloves"
  "glove_sport" = "sporty_gloves"; "sporty" = "sporty_gloves"; "glove_driver" = "slick_gloves"; "slick" = "slick_gloves"; "handwrap" = "leather_handwraps"
  "motorcycle" = "motorcycle_gloves"; "glove_specialist" = "specialist_gloves"; "specialist" = "specialist_gloves" }

# items_game.txt (KeyValues) -> the blocks under items_game/<section>/<id>: id -> hashtable of their plain keys
function Kv-Blocks([string[]]$lines, [string[]]$sections) {
  $out = @{}; foreach ($x in $sections) { $out[$x] = @{} }
  $stack = New-Object Collections.Generic.List[string]; $pending = $null; $cur = $null
  foreach ($l in $lines) {
    $t = $l.Trim()
    if ($t -eq "{") { $stack.Add($pending); $pending = $null
      if ($stack.Count -eq 3 -and $out.ContainsKey($stack[1])) { $cur = @{}; $out[$stack[1]][$stack[2]] = $cur } elseif ($stack.Count -ne 4) { $cur = $null }
      continue }
    if ($t -eq "}") { if ($stack.Count) { $stack.RemoveAt($stack.Count - 1) }; if ($stack.Count -lt 3) { $cur = $null }; continue }
    if ($t -match '^"([^"]*)"\s*(?:"((?:[^"\\]|\\.)*)")?') {
      if ($null -ne $Matches[2]) { if ($cur -and $stack.Count -eq 3) { $cur[$Matches[1]] = $Matches[2] } } else { $pending = $Matches[1] }
    }
  }
  $out
}

function Build-SkinsList($s) {
  $pak = Join-Path (Csgo $s) "pak01_dir.vpk"
  $cache = Join-Path $Data "skins.txt"
  $stamp = "// pak01 $((Get-Item $pak).LastWriteTimeUtc.Ticks) knife-thumbnails-v2"
  if ((Test-Path $cache) -and (Get-Content $cache -TotalCount 1) -eq $stamp) { return $cache }
  $u = New-Object Text.UTF8Encoding $false
  $ig = (Vpk-Entries $pak "txt" "scripts/items")["items_game"]
  $en = (Vpk-Entries $pak "txt" "resource")["csgo_english"]
  if (-not $ig -or -not $en) { throw "items_game / csgo_english not found in pak01" }
  $igText = $u.GetString((Vpk-Read $pak $ig))
  $loc = @{}
  foreach ($m in [regex]::Matches($u.GetString((Vpk-Read $pak $en)), '(?m)^\s*"([^"]+)"\s+"((?:[^"\\]|\\.)*)"')) {
    $k = $m.Groups[1].Value.ToLower(); if (-not $loc.ContainsKey($k)) { $loc[$k] = $m.Groups[2].Value }
  }
  $name = { param($tag) $v = $loc[([string]$tag).TrimStart('#').ToLower()]; if ($v) { $v -replace '[\t\r\n]', ' ' } else { "" } }
  $b = Kv-Blocks ($igText -split "`n") @("paint_kits", "items", "prefabs")
  # an item's name is often in its prefab (weapon_ak47 -> weapon_ak47_prefab)
  $itemName = { param($it) $n = $it.item_name; $p = $it.prefab
    while (-not $n -and $p -and $b.prefabs[$p]) { $n = $b.prefabs[$p].item_name; $p = $b.prefabs[$p].prefab }
    & $name $n }
  $kits = @{}   # paint name -> id
  foreach ($id in $b.paint_kits.Keys) { $kits[$b.paint_kits[$id].name] = $id }
  $defOf = @{}  # weapon -> def
  foreach ($id in $b.items.Keys) { $n = $b.items[$id].name; if ($n -and -not $defOf.ContainsKey($n)) { $defOf[$n] = $id } }
  $out = New-Object Collections.Generic.List[string]
  $out.Add($stamp)
  # (the paint's own name tells apart the ones with one shown name: Doppler phases, Damascus Steel 90)
  $kitLine = { param($id) $k = $b.paint_kits[$id]; "$id`t$(if ($k.use_legacy_model -eq '1') { 1 } else { 0 })`t$(& $name $k.description_tag)`t$($k.name)" }
  # weapons: their names, then every pair once
  $weapons = @{}
  foreach ($m in [regex]::Matches($igText, '"\[([a-z0-9_-]+)\](weapon_[a-z0-9_]+)"') | Sort-Object { $_.Groups[2].Value }) {
    $kit = $kits[$m.Groups[1].Value]; $w = $m.Groups[2].Value; $def = $defOf[$w]
    if (-not $kit -or -not $def -or $weapons.ContainsKey("$w/$kit")) { continue }
    $weapons["$w/$kit"] = 1
    if (-not $weapons.ContainsKey($w)) { $weapons[$w] = 1; $out.Add("WN`t$def`t$w`t$(& $itemName $b.items[$def])") }
    $out.Add("W`t$def`t$w`t$(& $kitLine $kit)")
    $weapons["kit/$kit"] = 1
  }
  $knifeKeys = New-Object Collections.Generic.List[string]
  foreach ($id in $b.items.Keys | Where-Object { $_ -match '^\d+$' } | Sort-Object { [int]$_ }) {
    $it = $b.items[$id]
    if ($it.prefab -eq "melee_unusual") {
      $out.Add("K`t$id`t$($it.name)`t$(& $itemName $it)")
      $knifeKeys.Add($it.name)
    }
    elseif ($it.prefab -eq "hands_paintable") { $out.Add("G`t$id`t$(& $itemName $it)") }
  }
  $thumbs = Vpk-Entries $pak "vtex_c" "panorama/images/econ/default_generated"
  if (-not $thumbs.Count) { throw "Knife thumbnail catalog not found in pak01" }
  $bands = @{ light = 1; medium = 2; heavy = 4 }
  $byKnife = @{}
  foreach ($knife in $knifeKeys) { $byKnife[$knife] = @{} }
  $alternatives = ($knifeKeys | Sort-Object { -$_.Length } | ForEach-Object { [regex]::Escape($_) }) -join '|'
  $pattern = [regex]::new('^(' + $alternatives + ')_([a-z0-9_-]+)_(light|medium|heavy)_png$')
  foreach ($entry in $thumbs.Keys) {
    $hit = $pattern.Match($entry)
    if (-not $hit.Success) { continue }
    $id = $kits[$hit.Groups[2].Value]
    if ($null -eq $id -or [int]$id -le 0) { continue }
    $pairs = $byKnife[$hit.Groups[1].Value]
    $pairs[$id] = [int]$pairs[$id] -bor $bands[$hit.Groups[3].Value]
  }
  $countKnifePairs = 0
  foreach ($knife in $knifeKeys) {
    $pairs = $byKnife[$knife]
    foreach ($id in $pairs.Keys | Sort-Object { [int]$_ }) {
      $out.Add("KP`t$(& $kitLine $id)`t$knife`t$($pairs[$id])")
      $countKnifePairs++
    }
  }
  if (-not $countKnifePairs) { throw "No knife paint kits matched the shipped thumbnails" }
  foreach ($id in $b.paint_kits.Keys | Where-Object { $_ -match '^\d+$' } | Sort-Object { [int]$_ }) {
    $k = $b.paint_kits[$id]; $pn = $k.name
    if ($k.vmt_path -like "*paints_gloves*" -or $pn -like "glove_*") {
      $g = @($GlovePaintOf.Keys | Where-Object { $pn.StartsWith($_) })
      if ($g.Count -and $defOf[$GlovePaintOf[$g[0]]]) { $out.Add("GP`t$id`t$($defOf[$GlovePaintOf[$g[0]]])`t$(& $name $k.description_tag)`t$pn") }
    }
  }
  [IO.File]::WriteAllLines($cache, $out, $u)
  $count = { param($kind) @($out | Where-Object { $_.StartsWith("$kind`t") }).Count }
  Log "skins list: $(& $count 'W') weapon skins, $(& $count 'KP') knife and $(& $count 'GP') glove paints"
  $cache
}

# map names in a VPK directory: maps/<name>.vpk -> size (the biggest one is the map, others are its 3D sky)
function Vpk-Maps([string]$file) {
  $maps = @{}
  foreach ($kv in (Vpk-Entries $file "vpk" "maps").GetEnumerator()) {
    if ($kv.Key -notmatch 'skybox|3dsky') { $maps[$kv.Key] = $kv.Value.Length + $kv.Value.Preload.Count }
  }
  $maps
}

# the maps that come with CS2: game\csgo\maps\<name>.vpk, without menu / preview / vanity ones
function Official-Maps($s) {
  if (-not $s.Cs2Path) { return }
  $dir = Join-Path $s.Cs2Path "game\csgo\maps"
  if (-not (Test-Path $dir)) { return }
  $fix = @{ "dust2" = "Dust II" }
  foreach ($f in Get-ChildItem $dir -Filter "*.vpk") {
    $map = $f.BaseName
    if ($map -notmatch '^(de|cs|ar|dz|gd)_' -or $map -match '_vanity$') { continue }
    $words = ($map -replace '^[a-z]+_', '') -split '_' | ForEach-Object { if ($fix[$_]) { $fix[$_] } else { $_.Substring(0, 1).ToUpper() + $_.Substring(1) } }
    [pscustomobject]@{ Kind = "official"; Id = $map; Title = $words -join ' '; Map = $map; Preview = Join-Path $Data "maps\$map.png" }
  }
}

# every file of a VPK directory as "path/name.ext" with its size (only the tree is read, fast also for 1 GB)
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
public static class VpkTree {
  static string Str(BinaryReader r) {
    var b = new List<byte>();
    for (byte c; (c = r.ReadByte()) != 0;) b.Add(c);
    return Encoding.UTF8.GetString(b.ToArray());
  }
  public static Dictionary<string, long> List(string vpk) {
    var all = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    using (var fs = File.OpenRead(vpk))
    using (var r = new BinaryReader(fs)) {
      if (r.ReadUInt32() != 0x55AA1234) return all;
      var ver = r.ReadUInt32(); r.ReadUInt32();
      if (ver == 2) r.ReadBytes(16);
      for (string ext; (ext = Str(r)) != "";)
        for (string path; (path = Str(r)) != "";)
          for (string name; (name = Str(r)) != "";) {
            r.ReadUInt32(); var pre = r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt32(); var len = r.ReadUInt32(); r.ReadUInt16();
            r.ReadBytes(pre);
            all[(path == " " ? "" : path + "/") + name + "." + ext] = (long)pre + len;
          }
    }
    return all;
  }
}
'@

# What a workshop item is, from the files in its VPK: a map (maps/<name>.vpk) or a mod - weapons, models, sounds
# for every map. A map with its own models in the map
# stays a map: a mod is content outside maps/ next to no map or only a tiny one. Kept per VPK date.
$script:WsCache = @{}
# top folder of a mod's files -> what the list says it changes
$ModParts = [ordered]@{ "weapons" = "оружие"; "scripts" = "оружие"; "agents" = "агенты"; "models" = "модели"
  "sounds" = "звуки"; "soundevents" = "звуки"; "particles" = "эффекты"; "panorama" = "интерфейс" }

function Workshop-Items($s) {
  if (-not $s.Cs2Path) { return }
  $root = [IO.Path]::GetFullPath((Join-Path $s.Cs2Path "..\..\workshop\content\730"))
  if (-not (Test-Path $root)) { return }
  foreach ($d in Get-ChildItem -LiteralPath $root -Directory) {
    $parts = @(Get-ChildItem -LiteralPath $d.FullName -Filter "*.vpk" -File | Sort-Object Name)
    if (-not $parts.Count) { continue }  # old CS:GO .bin items
    $preferred = @($parts | Where-Object { $_.Name -like '*_dir.vpk' })
    if (-not $preferred.Count) { $preferred = @($parts | Where-Object { $_.Name -eq "$($d.Name).vpk" }) }
    if (-not $preferred.Count) { $preferred = @($parts | Where-Object { $_.BaseName -notmatch '_[0-9]{3}$' }) }
    $pd = Join-Path $d.FullName "publish_data.txt"
    $metadata = if ([IO.File]::Exists($pd)) { try { [IO.File]::ReadAllText($pd) } catch { '' } } else { '' }
    $stamp = (@($parts | ForEach-Object { "$($_.Name)|$($_.Length)|$($_.LastWriteTimeUtc.Ticks)" }) -join ';') + '|' + $metadata
    $cached = $script:WsCache[$d.FullName]
    if (-not $cached -or $cached.Stamp -cne $stamp) {
      $item = if ($preferred.Count -eq 1) { Workshop-Item $d $preferred[0] $parts $metadata }
      $cached = [pscustomobject]@{ Stamp = $stamp; Item = $item }
      $script:WsCache[$d.FullName] = $cached
      if ($preferred.Count -gt 1) { Log "Workshop $($d.Name): unlisted, more than one candidate VPK" }
    }
    if ($cached.Item) { $cached.Item }
  }
}

function Workshop-Item($d, $f, $archiveParts = $null, [string]$metadata = '') {
  if ($null -eq $archiveParts) {
    $archiveParts = @(Get-ChildItem -LiteralPath $d.FullName -Filter "*.vpk" -File)
    $pd = Join-Path $d.FullName "publish_data.txt"
    if ([IO.File]::Exists($pd)) { try { $metadata = [IO.File]::ReadAllText($pd) } catch { } }
  }
  $files = try { [VpkTree]::List($f.FullName) } catch { return $null }
  $maps = @{}
  foreach ($k in $files.Keys) {
    if ($k -match '^maps/([^/]+)\.vpk$' -and $Matches[1] -notmatch 'skybox|3dsky') { $maps[$Matches[1]] = $files[$k] }
  }
  $tops = @{}; foreach ($k in $files.Keys) { $tops[($k -split '/')[0]] = 1 }
  $parts = @($ModParts.Keys | Where-Object { $tops.ContainsKey($_) } | ForEach-Object { $ModParts[$_] } | Select-Object -Unique)
  $biggest = ($maps.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 1)
  $isMod = $parts.Count -and (-not $biggest -or $biggest.Value -lt 1MB)
  if (-not $isMod -and -not $maps.Count) { return $null }   # asset packs of nothing we know
  $title = if ($biggest) { $biggest.Key } else { $d.Name }
  if ($metadata -match '"title"\s+"([^"]+)"') { $title = $Matches[1] }
  [pscustomobject]@{
    Kind = $(if ($isMod) { "mod" } else { "workshop" }); Id = $d.Name; Title = $title
    # (a multi-part VPK: all its parts)
    Map = $(if ($biggest) { $biggest.Key } else { "" }); Size = ($archiveParts | Measure-Object Length -Sum).Sum; Parts = $parts
    Preview = Join-Path $Data "ws\$($d.Name).img"
  }
}

# subscribed CS2 workshop items that hold a map: Id, Title, Map (the name the console knows), Preview file
function Workshop-Maps($s) { Workshop-Items $s | Where-Object Kind -eq "workshop" }

# subscribed workshop mods (not maps): Id, Title, Size, Parts (what they change), Preview file
function Workshop-Mods($s) { Workshop-Items $s | Where-Object Kind -eq "mod" }

# the launcher's map with the mods that are on: "map_workshop <map item>,<mod>,<mod> <map>" mounts them all
# (checked); $null when there is nothing to type in (no map, or an official map without mods: +map does it)
function Session-MapCmd($s) {
  $mods = @(Mod-Ids $s)
  if ($s.MapKind -eq "workshop" -and $s.MapId) {
    $map = (Workshop-Maps $s | Where-Object Id -eq $s.MapId | Select-Object -First 1).Map
    if (-not $map) { return $null }
    return "map_workshop $((@($s.MapId) + $mods) -join ',') $map"
  }
  if ($s.MapId -and $mods.Count) { return "map_workshop $($mods -join ',') $($s.MapId)" }
  $null
}

# fd_ws.cfg: ws = numbered list, ws1 ws2 ... = exec fd + that map (fd.cfg execs this file)
function Write-WsCfg($s, [string]$cfg) {
  $maps = @(Workshop-Maps $s | Sort-Object Title)
  $alias = @("// fd_ws.cfg - generated by FakeDemo $Version from your subscribed workshop maps",
             "// ws = list, ws1 ws2 ... = load that map (exec fd first, so the fake settings apply)")
  $list = @('echo ""', 'echo "==================== WORKSHOP MAPS ===================="')
  $i = 0
  foreach ($m in $maps) {
    $i++
    $alias += "alias ws$i `"exec fd; map_workshop $($m.Id) $($m.Map)`""
    $list += "echo `"  ws$i   $($m.Title -replace '[";]', "'")   ($($m.Map))`""
  }
  if (-not $i) { $list += 'echo "  none: subscribe to a map in the Steam Workshop"' }
  $list += 'echo "  type ws<number>, e.g. ws1"', 'echo ""'
  $alias += 'alias ws "exec fd_blank; exec fd_ws_list"'
  # fdgo = the map chosen in the launcher with its mods, for when the launcher cannot type it in (no netcon)
  $go = Session-MapCmd $s
  if ($go) { $alias += "alias fdgo `"exec fd; $go`"" }
  [IO.File]::WriteAllLines((Join-Path $cfg "fd_ws.cfg"), [string[]]$alias)
  [IO.File]::WriteAllLines((Join-Path $cfg "fd_ws_list.cfg"), [string[]]$list)
}

# map previews into Documents\FakeDemo: official ones straight from the game (the 360p menu
# screenshot is a PNG inside its .vtex_c), workshop ones from the public Steam API, all at once
function Fetch-Previews($s) {
  $need = @(Official-Maps $s | Where-Object { -not (Test-Path $_.Preview) })
  if ($need) {
    New-Item -ItemType Directory -Force (Join-Path $Data "maps") | Out-Null
    $pak = Join-Path $s.Cs2Path "game\csgo\pak01_dir.vpk"
    $shots = Vpk-Entries $pak "vtex_c" "panorama/images/map_icons/screenshots/360p"
    foreach ($m in $need) {
      $e = $shots["$($m.Map)_png"]
      if (-not $e) { continue }
      $tex = Vpk-Read $pak $e
      $start = [BitConverter]::ToUInt32($tex, 0)   # resource size: the picture follows it
      if ($tex.Length -gt $start + 8 -and $tex[$start] -eq 0x89 -and $tex[$start + 1] -eq 0x50) {
        $out = [IO.File]::Create($m.Preview)
        try { $out.Write($tex, $start, $tex.Length - $start) } finally { $out.Dispose() }
      }
    }
  }

  $need = @(Workshop-Items $s | Where-Object { -not (Test-Path $_.Preview) })
  if (-not $need) { return }
  New-Item -ItemType Directory -Force (Join-Path $Data "ws") | Out-Null
  [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
  [Net.ServicePointManager]::DefaultConnectionLimit = 16   # .NET Framework allows 2 per host by default
  $body = "itemcount=$($need.Count)"
  for ($i = 0; $i -lt $need.Count; $i++) { $body += "&publishedfileids[$i]=$($need[$i].Id)" }
  $r = Invoke-RestMethod -Method Post -Uri "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/" -Body $body -ContentType "application/x-www-form-urlencoded"
  $jobs = foreach ($x in $r.response.publishedfiledetails) {
    if (-not $x.preview_url) { continue }
    $dst = Join-Path $Data "ws\$($x.publishedfileid).img"
    # .part first: the launcher never reads half a file
    @{ Dst = $dst; Task = (New-Object Net.WebClient).DownloadFileTaskAsync($x.preview_url, "$dst.part") }
  }
  foreach ($j in $jobs) {
    try { $j.Task.Wait(); Move-Item "$($j.Dst).part" $j.Dst -Force } catch { }
  }
}

# ---------------- plugins ----------------

# A pathless legacy list cannot prove ownership (including which CS2 copy it
# came from). Keep it for manual recovery; never guess with recursive deletion.
function Owned-PluginPath([string]$csgo, [string]$rel) {
  if ($rel -notmatch '\A(?:addons|panorama)(?:[\\/][^\\/:*?"<>|\x00]+)+\z') { throw 'invalid plugin receipt entry' }
  $root = [IO.Path]::GetFullPath($csgo).TrimEnd('\','/')
  $p = $root
  foreach ($part in ($rel -split '[\\/]')) {
    if ($part -in '.', '..' -or $part.TrimEnd(' ','.') -cne $part) { throw 'invalid plugin receipt component' }
    $p = Join-Path $p $part
    $i = Get-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue
    if ($i -and ($i.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "plugin path is redirected: $p" }
  }
  $p
}
function Load-Manifest([string]$csgo, [switch]$VerifyFiles) {
  if (-not (Test-Path -LiteralPath $ManifestFile)) { return }
  $m = Get-Content -LiteralPath $ManifestFile -Raw -Encoding UTF8 | ConvertFrom-Json
  if ($m.Schema -ne 1 -or $m.Game -isnot [string] -or $m.Game -ne [IO.Path]::GetFullPath($csgo) -or
      $m.Files -isnot [array] -or $m.ManagedMount -isnot [bool]) {
    throw 'plugin receipt missing a trusted installation path or belongs to another CS2 folder; nothing was removed'
  }
  if ($VerifyFiles) {
    foreach ($rel in $m.Files) {
      if ($rel -isnot [string]) { throw 'invalid plugin receipt entry' }
      $p = Owned-PluginPath $csgo $rel
      if (Test-Path -LiteralPath $p -PathType Container) { throw "plugin file became a directory: $p" }
    }
  }
  $m
}
function Save-PluginManifest {
  Write-Whole $ManifestFile (ConvertTo-Json -Depth 3 @{
    Schema=1; Game=[IO.Path]::GetFullPath($script:csgo); Files=@($script:put.ToArray()); ManagedMount=$script:managedMount
  })
}
function Assert-FreePluginSlot([string]$csgo) {
  $gi = Join-Path $csgo 'gameinfo.gi'
  if ((Patched $gi) -or (Get-Content -LiteralPath $gi -Raw) -match 'csgo/fd_addons/' -or (Test-Path -LiteralPath (Join-Path $csgo 'addons\metamod.vdf')) -or
      (Test-Path -LiteralPath (Join-Path $csgo 'addons\metamod_x64.vdf'))) {
    throw 'existing Metamod mount has no FakeDemo ownership receipt; keep it or select another CS2 installation'
  }
  foreach ($d in $OwnTrees) {
    if (Test-Path -LiteralPath (Join-Path $csgo $d)) { throw "$d is not confirmed as FakeDemo's; no files were changed" }
  }
}

function Patched($gi) { (Get-Content $gi -Raw) -match "csgo/addons/metamod" }

# a dependency zip: next to this script (full release), in the cache, or downloaded and checked
function Dep-Zip($d, $repo) {
  $cache = Join-Path $Data "deps"
  foreach ($p in (Join-Path $Here "deps\$($d.file)"), (Join-Path $cache $d.file)) {
    if ((Test-Path $p) -and (Get-FileHash $p -Algorithm SHA256).Hash -eq $d.sha256) { return $p }
  }
  New-Item -ItemType Directory -Force $cache | Out-Null
  $dst = Join-Path $cache $d.file
  $url = if ($d.download) { $d.download } else { "https://github.com/$repo/releases/download/$($deps.release)/$($d.file)" }
  $partial = "$dst.$PID.part"
  Log "downloading $($d.name) $($d.version)..."
  [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
  try {
    (New-Object Net.WebClient).DownloadFile($url, $partial)
    if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -ne $d.sha256) { throw "$($d.file): checksum mismatch, download refused" }
    Move-Item -LiteralPath $partial -Destination $dst -Force
  } finally {
    if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Force }
  }
  $dst
}

# The author's newest build (deps.json "latest"): a CS2 update breaks Metamod / CounterStrikeSharp until their
# authors ship a fix, and the pinned build kept crashing the game until a FakeDemo release. Asked at most every
# 6 hours. GitHub gives the file's SHA256 (checked); Metamod's build server gives none (HTTPS only, zip must open).
# $null = the pinned build is the newest; throws when offline (the caller falls back to the pinned one)
function Dep-Newest($d) {
  $cache = Join-Path $Data "deps"
  New-Item -ItemType Directory -Force $cache | Out-Null
  $state = Join-Path $cache ("newest_" + $d.file + ".txt")
  if ((Test-Path $state) -and ((Get-Date) - (Get-Item $state).LastWriteTime).TotalHours -lt 6) {
    $f = (Get-Content $state -Raw).Trim()
    if ($f -eq $d.file) { return $null }
    if (Test-Path (Join-Path $cache $f)) { return (Join-Path $cache $f) }
  }
  [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
  $wc = New-Object Net.WebClient; $wc.Headers.Add("User-Agent", "FakeDemo")
  $sha = $null
  if ($d.latest -match '^https://api\.github\.com/repos/([^/]+/[^/]+)/releases/latest$') {
    $repo = $Matches[1]
    try {
      $rel = $wc.DownloadString($d.latest) | ConvertFrom-Json
      $a = @($rel.assets | Where-Object { $_.name -like "$($d.asset)*.zip" })[0]
      if (-not $a) { throw "no $($d.asset)*.zip in $($rel.tag_name)" }
      $file = $a.name; $url = $a.browser_download_url
      if ($a.digest -match '^sha256:([0-9a-f]{64})$') { $sha = $Matches[1].ToUpper() }
    } catch {
      # the API refuses (403: 60 requests an hour per IP, shared behind a provider / VPN; a friend got it):
      # the release page redirects to its tag without counting, and the asset name is the prefix + version
      $api = $_.Exception.Message
      $req = [Net.HttpWebRequest]::Create("https://github.com/$repo/releases/latest")
      $req.Method = "HEAD"; $req.AllowAutoRedirect = $false; $req.UserAgent = "FakeDemo"
      $resp = $req.GetResponse()
      try { $loc = $resp.Headers["Location"] } finally { $resp.Close() }
      if ($loc -notmatch '/releases/tag/(v?([\w.+-]+))$') { throw "GitHub API: $api; release page: no tag in '$loc'" }
      $file = "$($d.asset)$($Matches[2]).zip"
      $url = "https://github.com/$repo/releases/download/$($Matches[1])/$file"
      Log "GitHub API refused ($api), the newest $($d.name) found through the release page"
    }
  } else {
    $file = $wc.DownloadString($d.latest).Trim()
    $url = $d.latest.Substring(0, $d.latest.LastIndexOf('/') + 1) + $file
  }
  if ($file -notmatch "^$([regex]::Escape($d.asset))[\w.+-]*\.zip$") { throw "unexpected newest file name '$file'" }
  $dst = Join-Path $cache $file
  if ($file -ne $d.file -and -not ((Test-Path $dst) -and (-not $sha -or (Get-FileHash $dst).Hash -eq $sha))) {
    Log "downloading the newest $($d.name): $file..."
    $wc.DownloadFile($url, "$dst.part")
    if ($sha -and (Get-FileHash "$dst.part").Hash -ne $sha) { Remove-Item "$dst.part"; throw "$file`: checksum mismatch, download refused" }
    try { [IO.Compression.ZipFile]::OpenRead("$dst.part").Dispose() } catch { Remove-Item "$dst.part"; throw "$file is not a whole zip" }
    Move-Item "$dst.part" $dst -Force
    # older newest builds go; the pinned one stays as the fallback
    Get-ChildItem $cache -Filter "$($d.asset)*.zip" | Where-Object { $_.Name -ne $file -and $_.Name -ne $d.file } | Remove-Item -Force -ErrorAction SilentlyContinue
  }
  Set-Content $state $file -Encoding ASCII
  if ($file -eq $d.file) { return $null }
  $dst
}

# writes a file into the game and remembers it in the manifest
function Reserve-PluginFiles([string[]]$paths) {
  $pending = New-Object 'System.Collections.Generic.List[string]'
  foreach ($rel in $paths) {
    $p = Owned-PluginPath $script:csgo $rel
    if ($rel -notin $script:put -and $rel -notin $pending) {
      if (Test-Path -LiteralPath $p) { throw "will not replace an existing file: $p" }
      $pending.Add($rel)
    }
  }
  if ($pending.Count) {
    foreach ($rel in $pending) { $null = $script:put.Add($rel) }
    Save-PluginManifest
  }
}
function Put([string]$rel, [scriptblock]$write) {
  if ($rel -notin $script:put) { Reserve-PluginFiles @($rel) }
  $p = Owned-PluginPath $script:csgo $rel
  New-Item -ItemType Directory -Force (Split-Path $p) | Out-Null
  & $write $p
}

function Plugins-On($s, $Account) {
  Need-Closed
  $script:csgo = [IO.Path]::GetFullPath((Csgo $s))
  $gi = Join-Path $script:csgo 'gameinfo.gi'
  if (Test-Path -LiteralPath $ManifestFile) { Plugins-Off $s }
  Assert-FreePluginSlot $script:csgo
  if (-not $Account) { $Account = Pick-Account $s }

  $deps = Get-Content (Join-Path $Here "deps.json") -Raw | ConvertFrom-Json
  $script:deps = $deps
  $script:put = New-Object Collections.ArrayList
  $script:managedMount = $false
  $null = New-Item -ItemType Directory -Force $Data
  Save-PluginManifest
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  try {
    # Metamod, CounterStrikeSharp, CS2-Bot-Controller (+ its CSS API), in that order
    foreach ($d in $deps.items) {
      $path = $null
      if ($d.PSObject.Properties['latest']) {   # not every item has one (Bot-Controller is pinned: its API changes)
        try { $path = Dep-Newest $d } catch { Log "WARNING newest $($d.name) not checked, the pinned $($d.version) is used: $($_.Exception.Message)" }
      }
      if ($path) { Log "$($d.name): $(Split-Path $path -Leaf) (newest from its author)" } else { $path = Dep-Zip $d $deps.repo }
      $zip = [IO.Compression.ZipFile]::OpenRead($path)
      try {
        $entries = @($zip.Entries | Where-Object { $_.Name })
        # Journal one archive's intended files before touching any of them.
        Reserve-PluginFiles @($entries | ForEach-Object { $_.FullName -replace '/', '\' })
        foreach ($e in $entries) {
          Put ($e.FullName -replace '/', '\') { param($p) [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $p, $true) }
        }
      } finally { $zip.Dispose() }
    }
    $css = "addons\counterstrikesharp"
    Put "$css\plugins\FakeMimic\FakeMimic.dll" { param($p) Copy-Item (Join-Path $Here "plugins\FakeMimic\FakeMimic.dll") $p }
    Put "$css\plugins\FakeMimic\models.txt" { param($p) Copy-Item (Join-Path $Here "game\models.txt") $p }
    # the skins menu: without the list it only says so, the game still starts
    try { $skins = Build-SkinsList $s; Put "$css\plugins\FakeMimic\skins.txt" { param($p) Copy-Item $skins $p } }
    catch { Log "WARNING skins list not made: $($_.Exception.Message)" }
    # the weapons of the mods that are on, for H > Modules > Mod weapons (a list per known mod in game\mods)
    foreach ($id in Mod-Ids $s) {
      $list = Join-Path $Here "game\mods\$id.txt"
      if (Test-Path $list) { Put "$css\plugins\FakeMimic\modweapons_$id.txt" { param($p) Copy-Item $list $p } }
    }
    Put "$css\shared\FakeMimicApi\FakeMimicApi.dll" { param($p) Copy-Item (Join-Path $Here "plugins\FakeMimicApi\FakeMimicApi.dll") $p }
    if ($s.FakeDirector) { Put "$css\plugins\FakeDirector\FakeDirector.dll" { param($p) Copy-Item (Join-Path $Here "plugins\FakeDirector\FakeDirector.dll") $p } }
    if ($s.FakeWallhack) { Put "$css\plugins\FakeWallhack\FakeWallhack.dll" { param($p) Copy-Item (Join-Path $Here "plugins\FakeWallhack\FakeWallhack.dll") $p } }
    # FakeMimic menu: compiled custom HUD layout
    foreach ($f in Get-ChildItem (Join-Path $Here "game\panorama") -Recurse -File) {
      Put ("panorama\" + $f.FullName.Substring((Join-Path $Here "game\panorama").Length + 1)) { param($p) Copy-Item $f.FullName $p }
    }
    # admin rights for the local player (css_* commands)
    $sid = $Account.SteamId64
    Put "$css\configs\admins.json" { param($p) Set-Content $p "{ `"fakedemo_owner`": { `"identity`": `"$sid`", `"flags`": [`"@css/root`"] } }" -Encoding ASCII }
    # skins give items their own ids, which CounterStrikeSharp refuses under "FollowCS2ServerGuidelines" (Valve's
    # rules for public servers; this one is the local -insecure server of the session, removed after it)
    $example = Join-Path $script:csgo "$css\configs\core.example.json"
    Put "$css\configs\core.json" { param($p)
      $text = if (Test-Path $p) { Get-Content $p -Raw } else { Get-Content $example -Raw }
      Set-Content $p ($text -replace '"FollowCS2ServerGuidelines"\s*:\s*true', '"FollowCS2ServerGuidelines": false') -Encoding ASCII }
  } finally {
    Save-PluginManifest
  }
  # gameinfo.gi: Metamod's search path must be the first Game entry
  if (-not (Patched $gi)) {
    New-Item -ItemType Directory -Force (Join-Path $Data "backup") | Out-Null
    Copy-Item $gi (Join-Path $Data "backup\gameinfo.gi.orig") -Force
    $text = (Get-Content $gi -Raw) -replace "(Game_LowViolence[^\r\n]*\r?\n)", "`$1$MetamodLine`r`n"
    $script:managedMount = $true
    Save-PluginManifest
    Write-Whole $gi $text
  }
  if (-not (Patched $gi)) { Plugins-Off $s; throw "could not edit gameinfo.gi, plugins taken out again" }
  Log "plugins ON ($($script:put.Count) files)"
}

# ---------------- workshop mods ----------------
# A Workshop add-on with weapons, models or sounds is loaded through the game's add-on system:
# "map_workshop <mod id> <map>" mounts the mod as an addon above the game's pak01 (its weapons.vdata and models
# win) and loads the map from the game. Load-Workshop types it in once the console answers.
$ModsDir = 'fd_addons'
function Mod-Ids($s) { @(([string]$s.Mods) -split '[,;\s]+' | Where-Object { $_ -match '^\d+$' } | Select-Object -Unique) }

function Remove-Plugins([string]$csgo, $manifest) {
  $dirs = @{}
  foreach ($rel in $manifest.Files) {
    $p = Owned-PluginPath $csgo $rel
    if (Test-Path -LiteralPath $p -PathType Leaf) { Remove-Item -LiteralPath $p -Force }
    $d = Split-Path -Parent $p
    while ($d.Length -gt $csgo.Length) { $dirs[$d] = 1; $d = Split-Path -Parent $d }
  }
  # These names are produced at runtime by the installed CSS/BotController, not by ZIP extraction.
  # Preserve diagnostics and the CSS updater's marker; unknown files and junctions are never swept.
  $runtime = @(
    @{ Relative='addons\counterstrikesharp\logs\.fd-probe'; Match='^(?:[^\\/]+\.log|log-(?:all|cssharp|FakeMimic|FakeDirector|FakeWallhack)\d{8}(?:_\d{3})?\.txt)$' }
    @{ Relative='addons\BotController\logs\.fd-probe'; Match='^BotController_\d{4}-\d{2}-\d{2}\.log$' }
    @{ Relative='addons\counterstrikesharp\gamedata\.fd-probe'; Match='^gamedata\.etag$' }
  )
  $tag = 'fd-session-' + [guid]::NewGuid().ToString('N')
  foreach ($spec in $runtime) {
    $logDir = Split-Path -Parent (Owned-PluginPath $csgo $spec.Relative)
    if (-not (Test-Path -LiteralPath $logDir -PathType Container)) { continue }
    foreach ($file in Get-ChildItem -LiteralPath $logDir -File -Force) {
      if ($file.Name -notmatch $spec.Match -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
      $dest = Join-Path $Data 'logs'
      $null = New-Item -ItemType Directory -Force $dest
      Move-Item -LiteralPath $file.FullName -Destination (Join-Path $dest "$tag-$($file.Name)")
    }
    $dirs[$logDir] = 1
  }
  # The plugins may create empty subdirectories not present in the archives.
  $ownedRoots = @('addons\metamod\.fd-probe','addons\counterstrikesharp\.fd-probe','addons\BotController\.fd-probe')
  foreach ($rel in $ownedRoots) {
    $dir = Split-Path -Parent (Owned-PluginPath $csgo $rel)
    if (Test-Path -LiteralPath $dir -PathType Container) {
      $pending = New-Object 'System.Collections.Generic.Stack[string]'
      $pending.Push($dir)
      while ($pending.Count) {
        $current = $pending.Pop()
        $dirs[$current] = 1
        foreach ($child in Get-ChildItem -LiteralPath $current -Directory -Force) {
          if (-not ($child.Attributes -band [IO.FileAttributes]::ReparsePoint)) { $pending.Push($child.FullName) }
        }
      }
    }
  }
  $archive = Join-Path $Data 'logs'
  if (Test-Path -LiteralPath $archive) {
    Get-ChildItem -LiteralPath $archive -Filter 'fd-session-*.log' -File | Where-Object {
      $_.Name -match '^fd-session-[0-9a-f]{32}-' -and $_.LastWriteTime -lt (Get-Date).AddDays(-14)
    } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue }
  }
  foreach ($d in $dirs.Keys | Sort-Object Length -Descending) {
    if ((Test-Path -LiteralPath $d -PathType Container) -and -not (Get-ChildItem -LiteralPath $d -Force)) {
      Remove-Item -LiteralPath $d -Force
    }
  }
}
function Plugins-Off($s) {
  Need-Closed
  $csgo = [IO.Path]::GetFullPath((Csgo $s))
  $gi = Join-Path $csgo 'gameinfo.gi'
  $m = Load-Manifest $csgo -VerifyFiles
  $null = Custom-CfgState $csgo  # validate both receipts before the first change
  if ($m) {
    if ($m.ManagedMount) {
      Retry-Io {
        $text = Get-Content -LiteralPath $gi -Raw
        $clean = $text -replace '[ \t]*Game[ \t]+csgo/addons/metamod[ \t]*\r?\n', ''
        if ($clean -cne $text) { Write-Whole $gi $clean }
      }
    } elseif (Patched $gi) { throw 'the mount is not owned by this FakeDemo receipt; it was not removed' }
    Retry-Io { Remove-Plugins $csgo $m }
    if (Patched $gi) { throw 'mount still present; manual inspection needed' }
    Remove-Item -LiteralPath $ManifestFile -Force
  } else {
    Assert-FreePluginSlot $csgo
  }
  Restore-CustomCfg $csgo
  try { Assert-FreePluginSlot $csgo }
  catch { throw "FakeDemo mount removed, but untracked files were kept: $($_.Exception.Message)" }
  Log 'plugins OFF, CS2 is clean'
}

# old layout: FakeMimic data/<map>/<folder>/*.fmr + data/menu.txt, FakeDirector data/<map>/<folder>/takes.json
function Import-OldData([string]$root, $settings) {
  # Check the entire import before copying. A retry may find identical files.
  $plan = @{}
  foreach ($folder in 'recordings','director') {
    $src = Join-Path $root $folder
    if (-not (Test-Path -LiteralPath $src)) { continue }
    $src = (Get-Item -LiteralPath $src).FullName
    $dst = if ($folder -eq 'director') { Join-Path $Data 'takes' } else { Join-Path $Data 'recordings' }
    foreach ($file in Get-ChildItem -LiteralPath $src -Force -File -Recurse) {
      $rel = $file.FullName.Substring($src.Length + 1)
      $target = if ($rel -eq 'menu.txt') { Join-Path $Data $rel } else { Join-Path $dst $rel }
      if ($plan.ContainsKey($target)) { throw "two migration sources for $target" }
      $plan[$target] = $file.FullName
    }
  }
  $snap = Join-Path $root 'backup\keys_snapshot.vcfg'
  if (Test-Path -LiteralPath $snap -PathType Leaf) {
    $plan[(Join-Path $Data "backup\keys_$((Pick-Account $settings).Id).vcfg")] = $snap
  }
  foreach ($target in @($plan.Keys)) {
    if (-not (Test-Path -LiteralPath $target)) { continue }
    if (-not [IO.File]::Exists($target) -or
        (Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $plan[$target]).Hash) {
      throw "migration conflict: $target already exists; no files imported"
    }
    $plan.Remove($target)
  }
  foreach ($target in $plan.Keys) {
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
    [IO.File]::Copy($plan[$target], $target, $false)
  }
  Log "migration: $($plan.Count) new files copied"
}

# ---------------- launch ----------------

# console port and password of this run: the launcher's own netcon setting, or the session one
# for a workshop map and with plugins (Takes > Watch types playdemo into it); port 0 = no netcon
function Netcon-Of($s) {
  if ([int]$s.NetconPort -gt 0) { return @{ Port = [int]$s.NetconPort; Pass = $s.NetconPassword } }
  if (($s.MapKind -eq "workshop" -and $s.MapId) -or @(Mod-Ids $s).Count -or $s.Plugins) { return @{ Port = $SessionPort; Pass = $SessionPass } }
  @{ Port = 0; Pass = "" }
}

function Launch-Args($s) {
  $a = @()
  # always -insecure (krot, 2026-11-12: the launcher is never for VAC play). Plugins and HLAE need it, and
  # without it CS2 opens no netcon port, so a workshop map or a mod could not be typed in
  $a += "-insecure"
  $nc = Netcon-Of $s
  if ($nc.Port) {
    $a += "-netconport", $nc.Port
    if ($nc.Pass) { $a += "-netconpassword", $nc.Pass }
  }
  if ($s.LaunchOptions) { $a += ($s.LaunchOptions -split '\s+' | Where-Object { $_ }) }
  # a map needs the custom mode from exec fd, or fd_fake.cfg does not run on it
  if ($s.ExecFd -or $s.MapId) { $a += "+exec", "fd" }
  # fd_v3.js: V3 keys in a demo, fake keys after it
  if ($s.Hlae) { $a += "+exec", "fd_hlae" }
  # a workshop map or a mod is not mounted yet when the command line runs: Load-WorkshopMap types it in later
  if ($s.MapId -and $s.MapKind -ne "workshop" -and -not @(Mod-Ids $s).Count) { $a += "+map", $s.MapId }
  $a
}

# ---------------- netcon (the game console over TCP, as HLAE tools use it) ----------------

function Netcon-Send($stream, [string]$text) {
  $bytes = [Text.Encoding]::UTF8.GetBytes("$text`n")
  $stream.Write($bytes, 0, $bytes.Length); $stream.Flush()
}

# console text until nothing new came for $quietMs, or $maxMs passed
function Netcon-Read($stream, [int]$quietMs, [int]$maxMs) {
  $buf = New-Object byte[] 65536; $out = New-Object Text.StringBuilder
  $all = [Diagnostics.Stopwatch]::StartNew(); $quiet = [Diagnostics.Stopwatch]::StartNew()
  while ($quiet.ElapsedMilliseconds -lt $quietMs -and $all.ElapsedMilliseconds -lt $maxMs) {
    if ($stream.DataAvailable) {
      $n = $stream.Read($buf, 0, $buf.Length)
      [void]$out.Append([Text.Encoding]::UTF8.GetString($buf, 0, $n)); $quiet.Restart()
    } else { Start-Sleep -Milliseconds 100 }
  }
  $out.ToString()
}

# The client loads a workshop map with map_workshop <id> <map> (host_workshop_map is for dedicated
# servers and does nothing here). It only works once the game runs its console and Steam has mounted the workshop
# content, both after the command line ran. netcon accepts long before that and stays silent, so
# readiness is an echo coming back; then the menu load settles and the map is typed in.
# Everything the console says goes to Documents\FakeDemo\netcon.log.
function Load-WorkshopMap($s) {
  $nc = Netcon-Of $s
  $client = $null
  $deadline = (Get-Date).AddMinutes(4)
  while (-not $client -and (Get-Date) -lt $deadline -and (Cs2-Running)) {
    $c = New-Object Net.Sockets.TcpClient
    try { $c.Connect("127.0.0.1", $nc.Port); $client = $c } catch { $c.Dispose(); Start-Sleep -Milliseconds 500 }
  }
  if (-not $client) { Log "WARNING game console not reachable: in game type fdgo to load the map"; return }
  $netLog = Join-Path $Data "netcon.log"
  try { [IO.File]::WriteAllText($netLog, "") } catch { }   # only a debug copy of what the game answered
  function Heard([string]$text) { if ($text) { Append-Shared $netLog $text } ; $text }
  try {
    $st = $client.GetStream()
    if ($nc.Pass) { Netcon-Send $st "PASS $($nc.Pass)" }
    # 1. the console executes commands
    $ready = $false; $menu = $false; $tries = 0
    while (-not $ready -and (Get-Date) -lt $deadline -and (Cs2-Running)) {
      # the password again now and then, in case the game dropped it while loading
      if ($nc.Pass -and $tries -and $tries % 5 -eq 0) { Netcon-Send $st "PASS $($nc.Pass)" }
      $tries++
      Netcon-Send $st "echo fdready"
      $said = Heard (Netcon-Read $st 2000 2000)
      $ready = $said -match 'fdready'
      $menu = $menu -or $said -match 'MaybeSwitchToGameLoop|safe to update the app'
    }
    if (-not $ready) { Log "WARNING game console never answered: in game type fdgo to load the map"; return }
    # 2. the main menu finished loading. Waiting for a quiet console took up to a minute (the menu keeps
    # printing), so: the game's own line for the menu loop, or that it told Steam it is up; then a short settle
    # (said before the console answered: then 4 s of silence, as before, ends the wait)
    $seen = $menu; $quiet = 0; $t = [Diagnostics.Stopwatch]::StartNew()
    while (-not $seen -and $quiet -lt 4 -and $t.Elapsed.TotalSeconds -lt 60 -and (Cs2-Running)) {
      $said = Heard (Netcon-Read $st 1000 1000)
      $seen = $said -match 'MaybeSwitchToGameLoop|safe to update the app'
      $quiet = if ($said) { 0 } else { $quiet + 1 }
    }
    Log "game menu ready after $([int]$t.Elapsed.TotalSeconds) s of waiting$(if (-not $seen) { ' (no menu line seen)' })"
    [void](Heard (Netcon-Read $st 1500 5000))
    # 3. the map; once more if the game said nothing about it. A workshop map: its item and its map name;
    # a mod: the mod's item and the map chosen in the launcher (from the game)
    # the addons go in one list: "map_workshop <map item>,<mod>,<mod> <map>" mounts them all (checked)
    $mods = @(Mod-Ids $s)
    if ($s.MapKind -eq "workshop") {
      $map = (Workshop-Maps $s | Where-Object Id -eq $s.MapId | Select-Object -First 1).Map
      if (-not $map) { Log "WARNING workshop item $($s.MapId) not found on disk: is it still subscribed?"; return }
      $item = (@($s.MapId) + $mods) -join ','
    } elseif ($s.MapId) { $item = $mods -join ','; $map = $s.MapId }
    else {
      # no map chosen: how to go in with the mods
      Netcon-Send $st "echo [FakeDemo] mods: map_workshop $($mods -join ',') de_mirage (any map)"
      Log "mods $($mods -join ','): no map chosen, in game: map_workshop $($mods -join ',') <map>"
      return
    }
    Netcon-Send $st "find workshop"   # into netcon.log: which workshop commands this game build has
    [void](Heard (Netcon-Read $st 1500 5000))
    for ($try = 1; $try -le 2; $try++) {
      Log "loading $map$(if ($mods.Count) { " with mods $($mods -join ',')" }): map_workshop $item $map$(if ($try -gt 1) { ', again' })"
      Netcon-Send $st "map_workshop $item $map"
      $reply = Heard (Netcon-Read $st 5000 30000)
      $lines = @($reply -split "`r?`n" | Where-Object { $_ -match 'workshop|map|fail|error|unknown|loading|addon' } | Select-Object -First 6)
      foreach ($l in $lines) { Log "  game: $($l.Trim())" }
      if ($lines -or -not (Cs2-Running)) { break }
    }
  } catch { Log "WARNING workshop map not sent: $($_.Exception.Message)" }
  finally { $client.Close() }
}

function Wait-Cs2Start {
  $deadline = (Get-Date).AddMinutes(5)
  while (-not (Cs2-Running)) {
    if ((Get-Date) -gt $deadline) { throw "CS2 did not start within 5 minutes" }
    Start-Sleep -Seconds 2
  }
}

# The H menu in a window over the game (overlay\FakeDemoOverlay.exe): it finds the game console itself
# and tells FakeMimic to draw the menu there. Without it the menu stays in the game's HUD.
function Start-Overlay($s) {
  $exe = Join-Path $Here "overlay\FakeDemoOverlay.exe"
  if (-not (Test-Path $exe)) { Log "menu window not found ($exe): the menu stays in the game's HUD"; return }
  # Inherit the same action catalogue and the actual session paths, including test overrides.
  $env:FAKEDEMO_KEYS = ConvertTo-Json -Compress -Depth 4 -InputObject @{
    File = $KeysFile; Cfg = (Join-Path (Csgo $s) "cfg"); Actions = $KeyActions
  }
  try { $proc = Start-Process -FilePath $exe -WindowStyle Hidden -PassThru } finally { Remove-Item Env:FAKEDEMO_KEYS }
  Log "menu window started"
  $proc
}

# ---------------- HLAE ----------------
# With "through HLAE" on, HLAE starts the game itself (it must hook it from the first moment): the fake
# session runs with HLAE, so a demo recorded there plays with mirv_streams right away (H > Demos > Watch)

# HLAE.exe from a path given as the file, its folder or the folder above it; only a full HLAE (the hook next to it)
# [IO.Path] and not Join-Path: Join-Path throws on a drive that is not there (a saved path on an unplugged disk)
function Hlae-Exe([string]$p) {
  if (-not $p) { return $null }
  try {
    foreach ($f in @($p, [IO.Path]::Combine($p, "HLAE.exe"), [IO.Path]::Combine($p, "HLAE\HLAE.exe"))) {
      if ((Test-Path -LiteralPath $f -PathType Leaf) -and
          (Test-Path -LiteralPath ([IO.Path]::Combine([IO.Path]::GetDirectoryName($f), "x64\AfxHookSource2.dll")) -PathType Leaf)) { return $f }
    }
  } catch {}
  $null
}

# HLAE can be installed anywhere and the installer writes no path to the registry, but it leaves a shortcut
function Hlae-FromShortcuts {
  try {
    $shell = New-Object -ComObject WScript.Shell
    $links = @(
      foreach ($d in "CommonPrograms", "Programs") {
        Get-ChildItem -LiteralPath ([Environment]::GetFolderPath($d)) -Recurse -File -Filter "*HLAE*.lnk" -ErrorAction SilentlyContinue
      }
      foreach ($d in "CommonDesktopDirectory", "DesktopDirectory") {
        Get-ChildItem -LiteralPath ([Environment]::GetFolderPath($d)) -File -Filter "*HLAE*.lnk" -ErrorAction SilentlyContinue
      }
    )
    foreach ($l in $links) {
      $link = $shell.CreateShortcut($l.FullName)
      # an installer's shortcut can point at its own icon: the working folder is then the real place
      foreach ($p in @($link.TargetPath, $link.WorkingDirectory)) { $exe = Hlae-Exe $p; if ($exe) { return $exe } }
    }
  } catch {}
  $null
}

# the folder chosen in the launcher first, then the usual places, then the shortcuts
function Find-Hlae($s) {
  foreach ($p in @($s.HlaePath, "${env:ProgramFiles(x86)}\HLAE", "$env:ProgramFiles\HLAE")) {
    $exe = Hlae-Exe $p
    if ($exe) { return $exe }
  }
  Hlae-FromShortcuts
}

function Update-Hlae([string]$exe) {
  $installedPaths = @(${env:ProgramFiles(x86)}, $env:ProgramFiles) | Where-Object { $_ } |
    ForEach-Object { Join-Path $_ "HLAE\HLAE.exe" }
  if ($exe -notin $installedPaths) { return }

  $lock = New-Object Threading.Mutex($false, "Local\FakeDemo.HlaeUpdate")
  $locked = $false
  $installer = $null
  try {
    try { $locked = $lock.WaitOne() }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (Get-Process -Name cs2, HLAE -ErrorAction SilentlyContinue) {
      Log "HLAE update skipped: CS2 or HLAE is already running"
      return
    }

    $current = [version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/advancedfx/advancedfx/releases/latest" -TimeoutSec 6
    if ($release.tag_name -notmatch '^v(\d+\.\d+\.\d+)$') { throw "unexpected HLAE release tag" }
    $latest = [version]$Matches[1]
    if ($latest -le $current) { Log "HLAE $current is up to date"; return }

    $asset = $release.assets | Where-Object name -eq "HLAE_Setup.exe" | Select-Object -First 1
    $url = "https://github.com/advancedfx/advancedfx/releases/download/$($release.tag_name)/HLAE_Setup.exe"
    if (-not $asset -or $asset.browser_download_url -cne $url -or $asset.digest -notmatch '^sha256:([a-fA-F0-9]{64})$') {
      throw "official HLAE installer or its SHA-256 is missing"
    }
    $hash = $Matches[1]
    $installer = Join-Path $env:TEMP ("FakeDemo-HLAE-{0}.exe" -f [Guid]::NewGuid())
    Log "downloading official HLAE installer $latest..."
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $installer -TimeoutSec 60
    if ((Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash -ne $hash) { throw "HLAE installer SHA-256 mismatch" }
    if (Get-Process -Name cs2, HLAE -ErrorAction SilentlyContinue) {
      Log "HLAE update skipped: CS2 or HLAE started during download"
      return
    }

    Log "installing HLAE $latest..."
    $setup = Start-Process -FilePath $installer -ArgumentList "/quiet", "/norestart" -Wait -PassThru
    if ($setup.ExitCode -notin 0, 3010) { throw "HLAE installer exited with code $($setup.ExitCode)" }
    $installed = [version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion
    if ($installed -lt $latest) { throw "HLAE still reports version $installed after setup" }
    Log "HLAE updated: $current -> $installed"
  } finally {
    if ($installer) { Remove-Item -LiteralPath $installer -Force -ErrorAction SilentlyContinue }
    if ($locked) { $lock.ReleaseMutex() }
    $lock.Dispose()
  }
}

function Find-HlaeForLaunch($s) {
  $exe = Find-Hlae $s
  if (-not $exe) { throw "HLAE not found: install it (advancedfx.org) or set its folder in the launcher" }
  try { Update-Hlae $exe } catch { Log "WARNING HLAE update failed: $($_.Exception.Message)" }
  $exe = Hlae-Exe $exe
  if (-not $exe) { throw "HLAE executable or its CS2 hook is missing after the update check" }
  $exe
}

function Start-Cs2($s, [string[]]$a, [string]$hlae) {
  if ($a -notcontains "-insecure") { $a = @("-insecure") + $a }   # the launcher's Watch too
  if ($env:FAKEDEMO_DATA) { $a += "-fakedemo-profile=$([Uri]::EscapeDataString([IO.Path]::GetFullPath($Data)))" }
  if (-not $s.Hlae) {
    Log "starting CS2: $($a -join ' ')"
    Start-Process (Join-Path (Steam-Path) "steam.exe") -ArgumentList (@("-applaunch", "730") + $a)
    return
  }
  if (-not $hlae) { $hlae = Find-HlaeForLaunch $s }
  $cs2 = Join-Path $s.Cs2Path "game\bin\win64\cs2.exe"
  $line = (@("-steam") + $a | ForEach-Object { if ($_ -match '\s') { "`"$_`"" } else { $_ } }) -join ' '
  Log "starting CS2 through HLAE: $line"
  Start-Process $hlae -ArgumentList "-customLoader", "-noGui", "-autoStart",
    "-hookDllPath", "`"$(Join-Path (Split-Path $hlae) 'x64\AfxHookSource2.dll')`"", "-programPath", "`"$cs2`"", "-cmdLine", "`"$($line -replace '"', '\"')`""
}

# CounterStrikeSharp knows where things are inside one CS2 build. On an older build (a friend's copy, 2026-11-14:
# 25947352) its calls landed in the wrong place and the game crashed giving a mod weapon. The build FakeDemo was
# last tested on: raise it at each release (Steam appmanifest_730.acf "buildid")
$TestedCs2Build = 27215354

function Cs2-Build($s) {
  $acf = try { Join-Path (Split-Path (Split-Path $s.Cs2Path)) "appmanifest_730.acf" } catch { "" }
  if (-not $acf -or -not (Test-Path $acf)) { return 0 }
  $m = Select-String -Path $acf -Pattern '"buildid"\s+"(\d+)"' | Select-Object -First 1
  if ($m) { [int64]$m.Matches[0].Groups[1].Value } else { 0 }
}

function Check-Cs2Build($s) {
  $b = Cs2-Build $s
  if ($b -and $b -lt $TestedCs2Build) {
    Log "WARNING CS2 build $b is older than $TestedCs2Build that the plugins were tested on: the game may crash (update CS2 in Steam: Properties > Installed files > Verify)"
  }
}

function Wait-ForGameExit {
  while (Cs2-Running) {
    Wait-Process cs2 -ErrorAction SilentlyContinue
    if (Cs2-Running) { Start-Sleep -Seconds 1 }
  }
}
function Play($s) {
  $gate = Update-Lock
  $held = $false
  try {
    try { $held = $gate.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held = $true }
    if (-not $held) { throw 'an update or another Play session is in progress' }
    $work = Join-Path $Here '.fakedemo-update'
    if (Test-Path -LiteralPath $work) {
      if (((Get-Item -LiteralPath $work -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
          -not (Read-UpdateJournal $work).Committed) {
        throw 'unfinished update; run update again with CS2 closed to recover the previous files'
      }
    }
    Invoke-PlaySession $s
  } finally {
    if ($held) { $gate.ReleaseMutex() }
    $gate.Dispose()
  }
}
function Invoke-PlaySession($s) {
  Need-Closed
  $csgo = Csgo $s
  $null = Custom-CfgState $csgo
  if (Test-Path -LiteralPath $ManifestFile) { Plugins-Off $s }
  Assert-FreePluginSlot $csgo
  # Capture the actual local profile once; Steam's active user can change during Play.
  try { $account = Pick-Account $s } catch { if ($s.Plugins -or $s.SteamAccount) { throw }; $account = $null }
  $hlae = if ($s.Hlae) { Find-HlaeForLaunch $s }
  $workshop = ($s.MapKind -eq 'workshop' -and $s.MapId) -or @(Mod-Ids $s).Count
  $failure = $null
  $overlayProcess = $null
  $launchAttempted = $false
  try {
    if ($account) { Retry-Io { Restore-OwnKeys $s -Account $account } }
    Retry-Io { Install-Cfg $s -Account $account }
    if ($s.Plugins) { Check-Cs2Build $s; Plugins-On $s -Account $account }
    $launchAttempted = $true
    Start-Cs2 $s (Launch-Args $s) $hlae
    Wait-Cs2Start
    if ($s.Plugins) {
      Log 'CS2 is running. Plugins come out when it closes - keep this running'
      try { $overlayProcess = Start-Overlay $s }
      catch { Log "WARNING overlay failed; game HUD remains available: $($_.Exception.Message)" }
    } else { Log 'started without plugins' }
    if ($workshop) { Load-WorkshopMap $s }
  } catch { $failure = $_ }
  finally {
    try {
      if (Cs2-Running) { Wait-ForGameExit; Start-Sleep -Seconds 3 }
      if ($overlayProcess -is [Diagnostics.Process] -and -not $overlayProcess.HasExited) { Stop-Process -InputObject $overlayProcess -ErrorAction SilentlyContinue }
      try { Plugins-Off $s }
      finally { if ($account -and $launchAttempted) { Retry-Io { Restore-OwnKeys $s -AfterSession -Account $account } } }
    } catch { if (-not $failure) { $failure = $_ } else { Log "WARNING cleanup also failed: $($_.Exception.Message)" } }
  }
  if ($failure) { throw $failure }
}

# ---------------- status / update ----------------

function Status($s) {
  $csgo = Csgo $s
  $gi = Join-Path $csgo "gameinfo.gi"
  if (-not (Test-Path -LiteralPath $gi -PathType Leaf)) { throw 'CS2 gameinfo.gi not found' }
  $m = $null
  $warning = try {
    $m = Load-Manifest $csgo
    $null = Custom-CfgState $csgo
    if (-not $m) { Assert-FreePluginSlot $csgo }
  } catch { $_.Exception.Message }
  $cfg = Join-Path $csgo "cfg\fd.cfg"
  $cfgVer = if (Test-Path $cfg) { if ((Get-Content $cfg -Raw) -match 'FAKE DEMO ([\d.]+)') { $Matches[1] } else { "old" } } else { "" }
  [pscustomobject]@{
    Version       = $Version
    Cs2Path       = $s.Cs2Path
    Cs2Running    = Cs2-Running
    PluginsOn     = (Patched $gi) -or [bool]$m -or [bool]$warning
    CleanupWarning = [string]$warning
    CleanupAvailable = -not $warning -and ([bool]$m -or (Test-Path -LiteralPath (Join-Path $Data "custom-cfg-lease.json")))
    GameinfoPatched = Patched $gi
    CfgVersion    = $cfgVer
    Data          = $Data
  }
}

function Latest-Release {
  $repo = (Get-Content (Join-Path $Here 'deps.json') -Raw | ConvertFrom-Json).repo
  if ($repo -notmatch '\A[A-Za-z0-9_-]+/[A-Za-z0-9_.-]+\z') { throw 'invalid release repository' }
  [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
  try {
    $r = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -Headers @{ 'User-Agent' = 'FakeDemo' }
  } catch {
    $code = try { [int]$_.Exception.Response.StatusCode } catch { 0 }
    if ($code -notin 403,429) { throw }
    $req = [Net.HttpWebRequest]::Create("https://github.com/$repo/releases/latest")
    $req.Method = 'HEAD'; $req.AllowAutoRedirect = $false; $req.UserAgent = 'FakeDemo'
    $resp = $req.GetResponse()
    try { $loc = $resp.Headers['Location'] } finally { $resp.Close() }
    if ($loc -notmatch (('\Ahttps://github\.com/' + [regex]::Escape($repo) + '/releases/tag/v(\d+\.\d+\.\d+)\z'))) { throw 'unexpected GitHub release redirect' }
    $v = $Matches[1]
    return [pscustomobject]@{Version=$v; Url="https://github.com/$repo/releases/download/v$v/FakeDemo-$v.zip"; SumsUrl="https://github.com/$repo/releases/download/v$v/SHA256SUMS.txt"; Notes=''}
  }
  if ($r.tag_name -notmatch '\Av(\d+\.\d+\.\d+)\z') { throw 'unexpected release tag' }
  $v = $Matches[1]
  $filename = "FakeDemo-$v.zip"
  $matches = @($r.assets | Where-Object { $_.name -ceq $filename })
  $base = "https://github.com/$repo/releases/download/v$v"
  if ($matches.Count -ne 1 -or $matches[0].browser_download_url -cne "$base/$filename") {
    throw "release v$v has no unambiguous exact Light ZIP"
  }
  $digest = if ($matches[0].digest -match '\Asha256:([a-fA-F0-9]{64})\z') { $Matches[1] }
  [pscustomobject]@{ Version=$v; Url="$base/$filename"; Sha256=$digest; SumsUrl="$base/SHA256SUMS.txt"; Notes=$r.body }
}

# Everything needed to understand a failure on someone else's PC, as one zip on the desktop: the launcher's and
# the game console's logs, CounterStrikeSharp's logs (kept by Plugins-Off), versions, the newest CS2 crash dumps.
# settings and exported text logs go without the netcon password. Returns the zip's path
function Make-Report($s, [string]$destination = [Environment]::GetFolderPath("Desktop")) {
  $id = [guid]::NewGuid().ToString("n")
  $tempRoot = [IO.Path]::GetFullPath($env:TEMP)
  $tmp = [IO.Path]::Combine($tempRoot, "fakedemo-report-$id")
  $zip = Join-Path $destination "FakeDemo-report-$(Get-Date -Format 'yyyyMMdd-HHmmssfff')-$id.zip"
  $partial = "$zip.partial"
  $notes = @()
  New-Item -ItemType Directory -Force $tmp | Out-Null
  try {
    foreach ($f in "last.log", "netcon.log", "launcher-error.log", "latest_error.txt") {
      $p = Join-Path $Data $f; if (Test-Path $p) { Copy-Item $p $tmp }
    }
    if (Test-Path -LiteralPath $SettingsFile) {
      $j = try {
        $parsed = Get-Content -LiteralPath $SettingsFile -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
        if ($parsed -isnot [pscustomobject]) { throw 'not an object' }
        $parsed
      } catch {
        $notes += 'settings.json skipped: unreadable or invalid'
        $null
      }
      if ($j) {
        if ($j.PSObject.Properties['NetconPassword']) { $j.NetconPassword = "" }
        $j | ConvertTo-Json -Depth 15 | Set-Content (Join-Path $tmp "settings.json") -Encoding UTF8
      }
    }
    $logs = Join-Path $Data "logs"
    if (Test-Path $logs) { Copy-Item $logs (Join-Path $tmp "css_logs") -Recurse }
    # left by tools\perfwatch.ps1 (development only, not in the release)
    $perf = Join-Path $Data "perf"
    if (Test-Path $perf) { Copy-Item $perf (Join-Path $tmp "perf") -Recurse }
    $info = @("FakeDemo $Version", "Windows $([Environment]::OSVersion.Version)", "made $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')")
    $acf = try { Join-Path (Split-Path (Split-Path $s.Cs2Path)) "appmanifest_730.acf" } catch { "" }
    if ($acf -and (Test-Path $acf)) { $info += "CS2 " + ((Select-String -Path $acf -Pattern '"(buildid|LastUpdated)"' | ForEach-Object { $_.Line.Trim() -replace '\s+', ' ' }) -join ', ') }
    $hl = try { Find-Hlae $s } catch { $null }
    $info += if ($hl) { "HLAE $((Get-Item $hl).VersionInfo.FileVersion) at $hl" } else { "HLAE not found" }
    $info += "settings: plugins=$($s.Plugins) hlae=$($s.Hlae) map=$($s.MapKind)/$($s.MapId) mods=$($s.Mods)"
    foreach ($n in Get-ChildItem (Join-Path $Data "deps") -Filter "newest_*.txt" -ErrorAction SilentlyContinue) { $info += "$($n.Name): $((Get-Content $n.FullName -Raw).Trim()) ($($n.LastWriteTime))" }
    # CS2's own small dumps (a few MB) from the last 3 days; the big Windows ones only by name
    $bin = try { Join-Path $s.Cs2Path "game\bin\win64" } catch { "" }
    if ($bin -and (Test-Path $bin)) {
      $dumps = @(Get-ChildItem $bin -Filter "cs2_*.mdmp" | Where-Object LastWriteTime -gt (Get-Date).AddDays(-3) | Sort-Object LastWriteTime -Descending | Select-Object -First 3)
      if ($dumps) { New-Item -ItemType Directory -Force (Join-Path $tmp "dumps") | Out-Null; $dumps | Copy-Item -Destination (Join-Path $tmp "dumps") }
      $info += "crash dumps (3 days): $(@($dumps).Count)"
    }
    $info += @(Get-ChildItem (Join-Path $env:LOCALAPPDATA "CrashDumps") -Filter "cs2*.dmp" -ErrorAction SilentlyContinue | Where-Object LastWriteTime -gt (Get-Date).AddDays(-3) | ForEach-Object { "windows dump: $($_.Name) $($_.LastWriteTime) $([int]($_.Length / 1MB)) MB" })
    Set-Content (Join-Path $tmp "info.txt") ($info + $notes) -Encoding UTF8
    foreach ($file in Get-ChildItem -LiteralPath $tmp -File -Recurse | Where-Object Extension -in ".txt", ".log", ".csv", ".tsv", ".json") {
      $text = [IO.File]::ReadAllText($file.FullName)
      $safe = if ($s.NetconPassword) { $text.Replace($s.NetconPassword, "[redacted]") } else { $text }
      $safe = Hide-NetconSecret $safe
      if ($safe -cne $text) { [IO.File]::WriteAllText($file.FullName, $safe) }
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($tmp, $partial, "Optimal", $false, [Text.Encoding]::UTF8)
    [IO.File]::Move($partial, $zip)
    $zip
  } finally {
    if ([IO.File]::Exists($partial)) { Remove-Item -LiteralPath $partial -Force -ErrorAction SilentlyContinue }
    $dir = Get-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    if ($dir -and $dir.FullName -eq $tmp -and $dir.Parent.FullName -eq $tempRoot.TrimEnd('\') -and
        -not ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
      Remove-Item -LiteralPath $dir.FullName -Recurse -Force -ErrorAction SilentlyContinue
    }
  }
}

function Report-Endpoint {
  $url = if ($env:FAKEDEMO_REPORT_URL) { $env:FAKEDEMO_REPORT_URL } else {
    try { (Get-Content (Join-Path $Here "deps.json") -Raw | ConvertFrom-Json).reportEndpoint } catch { $null }
  }
  if ($url -cmatch '^https://script\.google\.com/macros/s/[A-Za-z0-9_-]+/exec\z') { [uri]$url }
}

function New-ReportSummary($s) {
  $cs2 = try { Cs2-Build $s } catch { 0 }
  $hlae = try { $exe = Find-Hlae $s; if ($exe) { (Get-Item -LiteralPath $exe).VersionInfo.FileVersion } } catch { $null }
  if ($hlae -notmatch '^\d+(\.\d+){1,3}\z') { $hlae = "unknown" }
  $summary = @(
    "FakeDemo report 1"
    "FakeDemo: $Version"
    "Windows: $([Environment]::OSVersion.Version)"
    "CS2 build: $(if ($cs2) { $cs2 } else { 'unknown' })"
    "HLAE: $hlae (enabled: $([bool]$s.Hlae))"
    "Plugins requested: $([bool]$s.Plugins)"
    "Pinned plugin versions:"
  )
  $summary += (Get-Content (Join-Path $Here "deps.json") -Raw | ConvertFrom-Json).items |
    ForEach-Object { "  $($_.name): $($_.version)" }
  $summary += "Recent launcher events:"
  # Keep only known event labels. Raw messages include paths, console output and launch arguments.
  $events = foreach ($line in (Get-Content -LiteralPath $LogFile -Tail 100 -Encoding UTF8 -ErrorAction SilentlyContinue)) {
    if ($line -notmatch '^(\d{2}:\d{2}:\d{2}) (.*)$') { continue }
    $time = $Matches[1]
    $event = switch -Regex ($Matches[2]) {
      '^configs \S+ copied to ' { 'Copied game configs'; break }
      '^plugins ON \(' { 'Installed plugins'; break }
      '^plugins OFF, CS2 is clean$' { 'Removed plugins'; break }
      '^starting CS2 through HLAE:' { 'Requested CS2 launch through HLAE'; break }
      '^starting CS2:' { 'Requested CS2 launch'; break }
      '^CS2 is running\.' { 'CS2 was running'; break }
      '^WARNING CS2 build .* is older than ' { 'CS2 build is older than the tested build'; break }
      '^WARNING game console (not reachable|never answered):' { 'Game console did not respond'; break }
      '^ERROR: HLAE not found:' { 'HLAE executable was missing'; break }
      '^ERROR: ' { 'Launcher reported an error'; break }
    }
    if ($event) { "  $time $event" }
  }
  if ($events) { $summary += $events | Select-Object -Last 25 } else { $summary += "  No recognized events" }
  $summary -join "`n"
}

function Start-ReportUpload([uri]$endpoint, [string]$summary) {
  Add-Type -AssemblyName System.Net.Http
  [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
  $handler = [Net.Http.HttpClientHandler]::new()
  $handler.MaxAutomaticRedirections = 1    # Apps Script returns the result at script.googleusercontent.com
  $client = [Net.Http.HttpClient]::new($handler)
  $body = [Net.Http.StringContent]::new($summary, [Text.Encoding]::UTF8, "text/plain")
  try {
    $client.Timeout = [TimeSpan]::FromSeconds(20)
    $client.MaxResponseContentBufferSize = 64KB
    @{ Client = $client; Body = $body; Task = $client.PostAsync($endpoint, $body) }
  } catch { $body.Dispose(); $client.Dispose(); throw }
}

function Read-ReportReceipt($upload) {
  try {
    $response = $upload.Task.GetAwaiter().GetResult()
    try {
      if (-not $response.IsSuccessStatusCode) { throw "приёмник вернул HTTP $([int]$response.StatusCode)" }
      $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
      $result = try { $body | ConvertFrom-Json } catch { $null }
      if ($result.ok -is [bool] -and $result.ok -and $result.id -is [string] -and $result.id -cmatch '^[0-9a-f]{20}\z') {
        return $result.id
      }
      switch ($result.error) {
        "limit" { throw "дневной лимит приёмника исчерпан" }
        "busy" { throw "приёмник занят, попробуй позже" }
        default { throw "приёмник не подтвердил получение" }
      }
    } finally { $response.Dispose() }
  } finally { $upload.Body.Dispose(); $upload.Client.Dispose() }
}

# why the release check failed, in words for the launcher
function Check-Error($e) {
  while ($e.InnerException -and $e -is [Management.Automation.MethodInvocationException]) { $e = $e.InnerException }
  $code = try { [int]$e.Response.StatusCode } catch { 0 }
  $we = $e -as [Net.WebException]
  if ($code -eq 403 -or $code -eq 429) {
    $reset = try { [DateTimeOffset]::FromUnixTimeSeconds([long]$e.Response.Headers["X-RateLimit-Reset"]).LocalDateTime.ToString("HH:mm") } catch { "" }
    return "лимит GitHub: 60 запросов в час с одного IP (общий у провайдера или VPN)$(if ($reset) { ", снова можно в $reset" })"
  }
  if ($code -eq 407) { return "прокси просит пароль: лаунчер так не умеет" }
  if ($we -and $we.Status -eq [Net.WebExceptionStatus]::NameResolutionFailure) { return "не найден api.github.com: нет интернета или DNS не отвечает" }
  if ($we -and $we.Status -in [Net.WebExceptionStatus]::ConnectFailure, [Net.WebExceptionStatus]::Timeout) { return "GitHub не отвечает: провайдер, VPN или брандмауэр не пускают powershell.exe" }
  if ($we -and $we.Status -in [Net.WebExceptionStatus]::SecureChannelFailure, [Net.WebExceptionStatus]::TrustFailure) { return "не удалось защищённое соединение с GitHub (антивирус проверяет HTTPS или прокси): $($e.Message)" }
  $e.Message
}

function Update-Lock {
  $h = Text-Digest ([Text.Encoding]::UTF8.GetBytes([IO.Path]::GetFullPath($Here).TrimEnd('\','/').ToUpperInvariant()))
  New-Object Threading.Mutex($false, "Local\FakeDemo.Update.$h")
}

function Release-Checksum($release) {
  if ($release.Sha256 -match '\A[A-Fa-f0-9]{64}\z') { return [string]$release.Sha256 }
  if (-not $release.SumsUrl) { throw 'no published SHA-256 for the update' }
  $client = [Net.WebClient]::new()
  try { $lines = $client.DownloadString($release.SumsUrl) -split '\r?\n' } finally { $client.Dispose() }
  $name = [regex]::Escape("FakeDemo-$($release.Version).zip")
  $rows = @($lines | Where-Object { $_ -match "\A[A-Fa-f0-9]{64}[ \t]+(?:\*)?$name\z" })
  if ($rows.Count -ne 1) { throw 'no unambiguous Light ZIP SHA-256' }
  $rows[0].Substring(0,64)
}

function Update-Path([string]$root,[string]$rel) {
  if ($rel -notmatch '\A(?:FakeDemo\.exe|FakeDemo\.cmd|Start-HLAE\.cmd|Снять плагины\.cmd|fakedemo\.ps1|launcher\.ps1|VERSION|deps\.json|README\.md|CHANGELOG\.md|LICENSE-THIRD-PARTY\.md|package-manifest\.json|(?:game|plugins|overlay|third-party)(?:/[^\\/:*?"<>|\x00]+)+)\z') {
    throw "unexpected package path: $rel"
  }
  $at = [IO.Path]::GetFullPath($root)
  foreach ($n in $rel.Split('/')) {
    if ($n -in '.', '..' -or $n.TrimEnd(' ','.') -cne $n -or $n -match '\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|\z)') { throw 'invalid package component' }
    $at = Join-Path $at $n
    $info = Get-Item -LiteralPath $at -Force -ErrorAction SilentlyContinue
    if ($info -and ($info.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "update destination is redirected: $at" }
  }
  $at
}
function Expand-VerifiedUpdate([string]$zip,[string]$target,[string]$version) {
  Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
  $seen = @{}
  $reader = [IO.Compression.ZipFile]::OpenRead($zip)
  try {
    foreach ($entry in $reader.Entries) {
      if (-not $entry.Name) { continue } # do not extract ZIP directory entries
      if (-not $entry.FullName.StartsWith('FakeDemo/', [StringComparison]::Ordinal)) { throw 'unexpected update ZIP layout' }
      $rel = $entry.FullName.Substring(9)
      $p = Update-Path $target $rel
      if ($seen.ContainsKey($rel)) { throw "duplicate update file: $rel" }
      $seen[$rel] = $rel
      $null = New-Item -ItemType Directory -Force (Split-Path -Parent $p)
      [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$p,$false)
    }
  } finally { $reader.Dispose() }
  foreach ($name in @('FakeDemo.exe','FakeDemo.cmd','Start-HLAE.cmd','Снять плагины.cmd','fakedemo.ps1','launcher.ps1','VERSION','deps.json','README.md','CHANGELOG.md','LICENSE-THIRD-PARTY.md',
      'plugins/FakeMimic/FakeMimic.dll','plugins/FakeMimicApi/FakeMimicApi.dll','plugins/FakeDirector/FakeDirector.dll','plugins/FakeWallhack/FakeWallhack.dll',
      'overlay/FakeDemoOverlay.exe','overlay/FakeDemoOverlay.exe.config','overlay/WebView2Loader.dll','overlay/Microsoft.Web.WebView2.Core.dll','overlay/Microsoft.Web.WebView2.WinForms.dll','overlay/WebView2-LICENSE.txt','overlay/menu.html',
      'game/models.txt','game/cfg/fd.cfg','game/cfg/fd_actions.cfg','game/cfg/fd_fake.cfg','game/cfg/fd_blank.cfg','game/cfg/fd_help.cfg','game/cfg/fd_user.cfg','game/cfg/gamemode_custom_server.cfg',
      'game/panorama/layout/custom_game/fm_menu.vxml_c','game/panorama/styles/custom_game/fm_menu.vcss_c','game/v3/v3.cfg','game/v3/fd_v3.js','game/v3/v3_attach.js')) {
    if (-not $seen.ContainsKey($name)) { throw "incomplete update ZIP: missing $name" }
  }
  if ((Get-Content -LiteralPath (Join-Path $target 'VERSION') -Raw).Trim() -cne $version) { throw 'ZIP VERSION does not match the release' }
  if (-not $seen.ContainsKey('package-manifest.json')) { throw 'update has no package manifest' }
  $m = Get-Content -LiteralPath (Join-Path $target 'package-manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
  if ($m.schema -ne 1 -or $m.version -cne $version -or $m.files -isnot [array] -or $m.files.Count -ne $seen.Count - 1) {
    throw 'invalid package manifest'
  }
  $verified = @{}
  foreach ($f in $m.files) {
    $p = Update-Path $target $f.path
    if ($f.path -eq 'package-manifest.json' -or -not $seen.ContainsKey($f.path) -or $verified.ContainsKey($f.path) -or
        $f.sha256 -notmatch '\A[A-Fa-f0-9]{64}\z' -or (Get-FileHash -LiteralPath $p).Hash -ne $f.sha256) {
      throw 'package checksum or inventory mismatch'
    }
    $verified[$f.path] = $true
  }
  $seen.Values
}

function Install-UpdateFile([string]$source,[string]$destination,[string]$backup) {
  # File.Replace keeps the normal EXE path available. Windows may refuse to
  # replace the running image; callers roll back and can update via CLI.
  $null = New-Item -ItemType Directory -Force (Split-Path -Parent $destination)
  if (Test-Path -LiteralPath $destination -PathType Leaf) { [IO.File]::Replace($source,$destination,$backup) }
  else { [IO.File]::Move($source,$destination) }
}
function Read-UpdateJournal([string]$work) {
  $file = Join-Path $work 'journal.json'
  if (-not (Test-Path -LiteralPath $file)) { return }
  $j = Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json
  if ($j.Schema -ne 1 -or $j.Files -isnot [array] -or $j.Committed -isnot [bool]) { throw 'update journal unreadable; keep the recovery folder' }
  $j
}
function Repair-Update([string]$work) {
  $j = Read-UpdateJournal $work
  if (-not $j -or $j.Committed) { return }
  $files = @($j.Files)
  [array]::Reverse($files)
  foreach ($f in $files) {
    $dst = Update-Path $Here $f.Path
    $backup = Update-Path (Join-Path $work 'backup') $f.Path
    $stage = Update-Path (Join-Path $work 'stage') $f.Path
    if ($f.Existed -isnot [bool]) { throw 'ambiguous update journal entry' }
    if ($f.Existed -and (Test-Path -LiteralPath $backup -PathType Leaf)) {
      if (Test-Path -LiteralPath $dst -PathType Leaf) { [IO.File]::Replace($backup,$dst,[NullString]::Value) }
      else { [IO.File]::Move($backup,$dst) }
    }
    if (-not $f.Existed -and -not (Test-Path -LiteralPath $stage) -and (Test-Path -LiteralPath $dst -PathType Leaf)) {
      Remove-Item -LiteralPath $dst -Force
    }
  }
}
function Clear-UpdateWork([string]$work) {
  if (-not (Test-Path -LiteralPath $work)) { return }
  $expected = Join-Path ([IO.Path]::GetFullPath($Here)) '.fakedemo-update'
  $base = Get-Item -LiteralPath $work -Force
  if ($base.FullName -ne $expected -or ($base.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'unexpected update workspace' }
  if (Get-ChildItem -LiteralPath $work -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | Select-Object -First 1) {
    throw 'redirected entry in update workspace; left untouched'
  }
  Remove-Item -LiteralPath $work -Recurse -Force
}
function Update {
  $mutex = Update-Lock
  $held = $false
  $work = Join-Path $Here '.fakedemo-update'
  try {
    try { $held = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held = $true }
    if (-not $held) { throw 'an update is already running for this installation' }
    Need-Closed
    if (Test-Path -LiteralPath $work) {
      $marker = Join-Path $work 'owner'
      if (((Get-Item -LiteralPath $work -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
          -not (Test-Path -LiteralPath $marker -PathType Leaf) -or
          (Get-Content -LiteralPath $marker -Raw) -cne 'FakeDemo-owned update workspace v1') {
        throw 'unrecognized update workspace; it was kept untouched'
      }
      $recovery = Read-UpdateJournal $work
      Repair-Update $work
      Clear-UpdateWork $work
      if ($recovery -and -not $recovery.Committed) { Log "previous interrupted update rolled back" }
    }
    $r = Latest-Release
    $installed = (Get-Content -LiteralPath (Join-Path $Here 'VERSION') -Raw).Trim()
    if ([version]$r.Version -le [version]$installed) { Log "FakeDemo $installed is the newest"; return }
    $checksum = Release-Checksum $r
    $null = New-Item -ItemType Directory $work
    [IO.File]::WriteAllText((Join-Path $work 'owner'),'FakeDemo-owned update workspace v1')
    $zip = Join-Path $work 'payload.zip'
    try {
      $client = [Net.WebClient]::new()
      try { $client.DownloadFile($r.Url,$zip) } finally { $client.Dispose() }
      if ((Get-FileHash -LiteralPath $zip).Hash -ne $checksum) { throw 'update ZIP SHA-256 mismatch' }
      $stage = Join-Path $work 'stage'
      $backupRoot = Join-Path $work 'backup'
      $paths = @(Expand-VerifiedUpdate $zip $stage $r.Version)
      $order = @($paths | Where-Object { $_ -notin 'VERSION','FakeDemo.exe' } | Sort-Object) + @('FakeDemo.exe','VERSION')
      $files = @(foreach ($path in $order) {
        $dst = Update-Path $Here $path
        if (Test-Path -LiteralPath $dst -PathType Container) { throw "update would replace a directory: $path" }
        @{ Path=$path; Existed=[bool](Test-Path -LiteralPath $dst -PathType Leaf) }
      })
      Need-Closed
      $journal = Join-Path $work 'journal.json'
      $j = @{Schema=1; Committed=$false; Files=$files}
      Write-Whole $journal (ConvertTo-Json -Depth 4 $j)
      foreach ($f in $files) {
        $dst = Update-Path $Here $f.Path
        $source = Update-Path $stage $f.Path
        $backup = Update-Path $backupRoot $f.Path
        $null = New-Item -ItemType Directory -Force (Split-Path -Parent $backup)
        Install-UpdateFile $source $dst $backup
      }
      $j.Committed = $true
      Write-Whole $journal (ConvertTo-Json -Depth 4 $j)
    } catch {
      $failure = $_
      try { Repair-Update $work; Clear-UpdateWork $work }
      catch { throw "update failed and rollback could not finish: $($failure.Exception.Message); $($_.Exception.Message); turn off the launcher and keep .fakedemo-update" }
      throw $failure
    }
    try { Clear-UpdateWork $work } catch { Log "WARNING completed update; backup cleanup pending: $($_.Exception.Message)" }
    Log "updated $installed -> $($r.Version). Restart the launcher"
  } finally {
    if ($held) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
  }
}

# ---------------- main ----------------

if ($MyInvocation.InvocationName -ne '.') {
  try {
    $s = Load-Settings
    switch ($Command) {
      "play"      { Save-Settings $s; Play $s }
      "hlae"      { $exe = Find-HlaeForLaunch $s; Start-Process $exe -WorkingDirectory (Split-Path $exe) }
      "hlae-update" {
        $exe = Find-Hlae $s
        if (-not $exe) { throw "HLAE not found" }
        Update-Hlae $exe
      }
      "on"        {
        Need-Closed
        if (Test-Path -LiteralPath $ManifestFile) { Plugins-Off $s }
        Assert-FreePluginSlot (Csgo $s)
        $account = Pick-Account $s
        try { Install-Cfg $s -Account $account; Plugins-On $s -Account $account }
        catch { $failure = $_; try { Plugins-Off $s } catch { Log "WARNING cleanup failed: $($_.Exception.Message)" }; throw $failure }
        Log "plugins stay ON: start CS2 only with -insecure, run 'off' before normal play"
      }
      "off"       { Plugins-Off $s }
      "cfg"       { Need-Closed; $a = if ($s.SteamAccount) { Pick-Account $s }; Install-Cfg $s -Account $a }
      "status"    { Status $s | Format-List }
      "update"    { Update }
      "previews"  { Fetch-Previews $s }
      "report"    { Log "report: $(Make-Report $s)" }
      # for the launcher: newest release into latest.json (no file = no answer)
      "check"     {
        # the reason goes to latest_error.txt: the launcher used to say "no connection" for any failure
        $err = Join-Path $Data "latest_error.txt"
        if (Test-Path $err) { Remove-Item $err }
        try { $r = Latest-Release } catch { Set-Content $err (Check-Error $_.Exception) -Encoding UTF8; throw }
        $r | ConvertTo-Json | Set-Content (Join-Path $Data "latest.json") -Encoding UTF8
      }
      "uninstall" { Plugins-Off $s; foreach ($f in ($CfgFiles | Where-Object { $_ -ne "gamemode_custom_server.cfg" })) { $p = Join-Path (Csgo $s) "cfg\$f"; if (Test-Path $p) { Remove-Item $p } }; Log "FakeDemo removed from CS2 (your data stays in $Data)" }
      "migrate"   {
        if (-not $From) { throw "usage: fakedemo.ps1 migrate -From <old fakedemo folder>" }
        Import-OldData $From $s
      }
      default     { throw "unknown command '$Command' (play, off, status, cfg, update, uninstall, migrate, on)" }
    }
  } catch {
    Log "ERROR: $($_.Exception.Message)"
    exit 1
  }
}
