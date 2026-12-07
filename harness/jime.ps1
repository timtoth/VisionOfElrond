<#
.SYNOPSIS
  Client for the JiME Test Harness: drive and inspect Journeys in Middle-earth from the command line.

.DESCRIPTION
  Every command prints JSON, so a person or an AI agent can read the result and decide the next step.
  Run "jime.ps1 help" for the command list, and see README.md in this folder for the testing workflow.
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)] [string] $Command = "help",
    [Parameter(Position = 1, ValueFromRemainingArguments = $true)] [string[]] $Rest,
    [string] $GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Journeys in Middle-earth",
    [string] $Name,
    [string] $Region,
    [double] $Scale = 1,
    [int] $Padding = -1,
    [long] $After = 0,
    [string] $Contains,
    [int] $Max = 200,
    [int] $TimeoutSeconds = 180,
    [switch] $All,
    [switch] $Force,
    [switch] $Real
)

$ErrorActionPreference = "Stop"
$SteamAppId = 1003400
$HarnessDir = Join-Path $GameDir "BepInEx\harness"
$PluginsDir = Join-Path $GameDir "BepInEx\plugins"
$RepoDir = Split-Path $PSScriptRoot -Parent

function Out-Json($value) { $value | ConvertTo-Json -Depth 12 }

function Get-Connection {
    $tokenFile = Join-Path $HarnessDir "token.txt"
    $portFile = Join-Path $HarnessDir "port.txt"
    if (-not (Test-Path $tokenFile)) { throw "No harness token at $tokenFile. Is the harness installed and the game running? Try: jime.ps1 start" }
    $port = if (Test-Path $portFile) { (Get-Content $portFile -Raw).Trim() } else { "8317" }
    @{ Base = "http://127.0.0.1:$port"; Token = (Get-Content $tokenFile -Raw).Trim() }
}

function Invoke-Harness([string] $Method, [string] $Path, $Body = $null, [int] $Timeout = 30) {
    $c = Get-Connection
    $params = @{ Uri = "$($c.Base)$Path"; Method = $Method; Headers = @{ "X-Harness-Token" = $c.Token }; TimeoutSec = $Timeout; SkipHttpErrorCheck = $true; StatusCodeVariable = "status" }
    if ($null -ne $Body) { $params.Body = ($Body | ConvertTo-Json -Depth 8 -Compress); $params.ContentType = "application/json" }
    $result = Invoke-RestMethod @params
    if ($status -ge 400) { Out-Json $result; throw "Harness returned HTTP $status for $Method $Path" }
    $result
}

function Test-GameRunning { [bool](Get-Process JiME -ErrorAction SilentlyContinue) }

function Wait-ForHarness([int] $Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        try { return Invoke-Harness GET "/status" -Timeout 5 } catch { Start-Sleep -Milliseconds 1000 }
    }
    throw "The harness didn't answer within $Seconds seconds. Check BepInEx\LogOutput.log."
}

function Set-PluginEnabled([string] $Plugin, [bool] $Enabled) {
    if (Test-GameRunning) { throw "Close the game first: plugins are only loaded at startup." }
    $dir = Join-Path $PluginsDir $Plugin
    $on = Join-Path $dir "$Plugin.dll"; $off = "$on.disabled"
    if ($Enabled -and (Test-Path $off)) { Move-Item $off $on -Force }
    elseif (-not $Enabled -and (Test-Path $on)) { Move-Item $on $off -Force }
    @{ plugin = $Plugin; enabled = (Test-Path $on); disabledCopy = (Test-Path $off) }
}

function Get-PluginName([string] $which) {
    switch ($which) {
        "overlay" { "JiMEOverlay" }
        "harness" { "JiMETestHarness" }
        "cleanexit" { "JiMECleanExit" }
        default { throw "Plugin must be overlay, harness or cleanexit." }
    }
}

function Parse-Region([string] $value) {
    if (-not $value) { return $null }
    if ($value -in "popup", "tooltip", "panel") { return $value }
    $parts = $value -split "[,\s]+" | Where-Object { $_ }
    if ($parts.Count -ne 4) { throw "Region must be popup, tooltip, panel or 'x,y,width,height'." }
    @{ x = [double]$parts[0]; y = [double]$parts[1]; width = [double]$parts[2]; height = [double]$parts[3] }
}

function Arg([int] $i, [string] $what) {
    if (-not $Rest -or $Rest.Count -le $i) { throw "Missing $what. Run: jime.ps1 help" }
    $Rest[$i]
}

switch ($Command.ToLowerInvariant()) {
    "help" {
@"
JiME Test Harness client. Every command prints JSON.

Game
  start                      Launch the game through Steam and wait until the harness answers.
  status                     Harness and game status.
  quit                       Close the game; reports its exit code and any Windows crash event.
  install [harness|overlay|cleanexit]  Build and install a plugin into the game (game must be closed; default harness).
  plugin <overlay|harness|cleanexit> <on|off>   Enable or disable a plugin for the next launch (game must be closed).

Look
  state [-All]               Adventure, round, threat, heroes, enemies, map nodes (with ids and screen points), popup.
  popup                      The open popup's text and buttons.
  overlay                    The JiME Overlay's panel and tooltip state, if it's loaded.
  shot [-Name n] [-Region popup|tooltip|panel|'x,y,w,h'] [-Scale 0.5] [-Padding 12]
                             Screenshot; prints the PNG path.
  log [-After seq] [-Contains text] [-Max n]   Recent log lines from all plugins and Unity.
  mouse                      Where the game sees the mouse.
  front                      Bring the game window to the front (hover and real clicks refuse to run while it's covered).
  at <x> <y>                 What a click at that point would hit.
  tap <x> <y> [-Force]       Click at a point through NGUI, without the real mouse (works with other windows in front).

Act
  buttons [-Contains text]   Every visible menu/UI button with its index, label and screen box.
  ui <index|label> [-Real]   Press any visible UI button by label or object name, e.g. "ui Load Game". -Real uses a real mouse click.
                             Delete/reset buttons (and delete/reset-adventure popups) need -Force.
  press <index|label>        Press a popup button (like a click).
  click <nodeId>             Click a map token or terrain piece.
  focus <nodeId>             Centre the camera on a map node.
  hover <nodeId>             Move the real mouse over a map node (for tooltips).
  hover-enemy <enemyId>      Move the real mouse over an enemy's icon in the enemy bar.
  move <x> <y>               Move the real mouse to a game-window point (pixels from the top-left).
  clickat [<x> <y>]          A real left click at a game-window point (or where the mouse is).
  raw <GET|POST> <path> [json]   Call any endpoint directly.
"@
    }
    "start" {
        if (-not (Test-GameRunning)) { Start-Process "steam://rungameid/$SteamAppId" | Out-Null }
        Out-Json (Wait-ForHarness $TimeoutSeconds)
    }
    "quit" {
        if (-not (Test-GameRunning)) { Out-Json @{ quitting = $false; reason = "The game isn't running." }; break }
        $forced = $false
        $since = Get-Date
        $proc = Get-Process -Name JiME | Select-Object -First 1
        $null = $proc.Handle  # keep a handle so the exit code can be read after the process ends
        try { Invoke-Harness POST "/quit" | Out-Null } catch { Stop-Process -Name JiME; $forced = $true }
        # Wait for the process to end so a following install doesn't find the plugin file locked.
        $deadline = (Get-Date).AddSeconds(90)
        while ((Test-GameRunning) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
        if (Test-GameRunning) { Stop-Process -Name JiME -Force; $forced = $true; Start-Sleep 2 }
        # Windows logs an APPCRASH (Application Error, id 1000) a moment after a crash.
        Start-Sleep 3
        $crash = Get-WinEvent -FilterHashtable @{ LogName = "Application"; Id = 1000; StartTime = $since } -ErrorAction SilentlyContinue |
            Where-Object { $_.Message -match "JiME\.exe" } | Select-Object -First 1
        $exitCode = if ($proc.HasExited) { $proc.ExitCode } else { $null }
        Out-Json @{ quit = -not (Test-GameRunning); forced = $forced; exitCode = $exitCode; crashed = [bool]$crash; crash = $(if ($crash) { ($crash.Message -split "`n")[0..2] -join " " } else { $null }) }
    }
    "status" { Out-Json (Invoke-Harness GET "/status") }
    "install" {
        if (Test-GameRunning) { throw "Close the game first: the plugin file is in use while it runs." }
        $which = if ($Rest) { $Rest[0] } else { "harness" }
        $plugin = Get-PluginName $which
        $project = switch ($which) {
            "harness" { Join-Path $PSScriptRoot "JiMETestHarness.csproj" }
            "overlay" { Join-Path $RepoDir "JiMEOverlay.csproj" }
            "cleanexit" { Join-Path $RepoDir "cleanexit\JiMECleanExit.csproj" }
        }
        $dll = Join-Path $PluginsDir "$plugin\$plugin.dll"
        # Keep the plugin's on/off state: a disabled plugin gets its disabled copy replaced, not re-enabled.
        $wasDisabled = (Test-Path "$dll.disabled") -and -not (Test-Path $dll)
        $output = dotnet build $project -c Release -p:Deploy=true -p:GameDir="$GameDir" 2>&1
        if ($LASTEXITCODE -ne 0) { $output | Select-String "error" | ForEach-Object { $_.Line }; throw "Build failed." }
        if ($wasDisabled) { Move-Item $dll "$dll.disabled" -Force }
        Out-Json @{ installed = $which; enabled = (Test-Path $dll) }
    }
    "plugin" {
        $plugin = Get-PluginName (Arg 0 "plugin name")
        $state = Arg 1 "on|off"
        Out-Json (Set-PluginEnabled $plugin ($state -eq "on"))
    }
    "state" { Out-Json (Invoke-Harness GET ("/state" + $(if ($All) { "?all=1" } else { "" }))) }
    "popup" { Out-Json (Invoke-Harness GET "/popup") }
    "overlay" { Out-Json (Invoke-Harness GET "/overlay") }
    "shot" {
        $body = @{ scale = $Scale }
        if ($Name) { $body.name = $Name }
        $r = Parse-Region $Region
        if ($r) { $body.region = $r }
        if ($Padding -ge 0) { $body.padding = $Padding }
        Out-Json (Invoke-Harness POST "/screenshot" $body)
    }
    "log" {
        $q = "?after=$After&max=$Max"
        if ($Contains) { $q += "&contains=" + [uri]::EscapeDataString($Contains) }
        Out-Json (Invoke-Harness GET "/log$q")
    }
    "mouse" { Out-Json (Invoke-Harness GET "/mouse") }
    "front" { Out-Json (Invoke-Harness POST "/window/focus") }
    "at" { Out-Json (Invoke-Harness GET ("/ui/at?x=" + [int](Arg 0 "x") + "&y=" + [int](Arg 1 "y"))) }
    "tap" { $body = @{ x = [double](Arg 0 "x"); y = [double](Arg 1 "y") }; if ($Force) { $body.force = $true }; Out-Json (Invoke-Harness POST "/ui/tap" $body) }
    "buttons" {
        $q = if ($Contains) { "?contains=" + [uri]::EscapeDataString($Contains) } else { "" }
        Out-Json (Invoke-Harness GET "/ui/buttons$q")
    }
    "ui" {
        $target = Arg 0 "button index or label"
        $body = if ($target -match '^\d+$') { @{ index = [int]$target } } else { @{ label = ($Rest -join " ") } }
        if ($Force) { $body.force = $true }
        Out-Json (Invoke-Harness POST $(if ($Real) { "/ui/click" } else { "/ui/press" }) $body)
    }
    "press" {
        $target = Arg 0 "button index or label"
        $body = if ($target -match '^\d+$') { @{ index = [int]$target } } else { @{ label = ($Rest -join " ") } }
        if ($Force) { $body.force = $true }
        Out-Json (Invoke-Harness POST "/popup/press" $body)
    }
    "click" { Out-Json (Invoke-Harness POST "/node/click" @{ id = [int](Arg 0 "node id") }) }
    "focus" { Out-Json (Invoke-Harness POST "/node/focus" @{ id = [int](Arg 0 "node id") }) }
    "hover" { Out-Json (Invoke-Harness POST "/node/hover" @{ id = [int](Arg 0 "node id") }) }
    "hover-enemy" { Out-Json (Invoke-Harness POST "/enemy/hover" @{ id = [int](Arg 0 "enemy id") }) }
    "move" { Out-Json (Invoke-Harness POST "/mouse/move" @{ x = [double](Arg 0 "x"); y = [double](Arg 1 "y") }) }
    "clickat" { $body = if ($Rest) { @{ x = [double](Arg 0 "x"); y = [double](Arg 1 "y") } } else { @{} }; Out-Json (Invoke-Harness POST "/mouse/click" $body) }
    "raw" {
        $method = (Arg 0 "method").ToUpperInvariant(); $path = Arg 1 "path"
        $body = if ($Rest.Count -gt 2) { ($Rest[2..($Rest.Count - 1)] -join " ") | ConvertFrom-Json } else { $null }
        Out-Json (Invoke-Harness $method $path $body)
    }
    default { throw "Unknown command '$Command'. Run: jime.ps1 help" }
}
