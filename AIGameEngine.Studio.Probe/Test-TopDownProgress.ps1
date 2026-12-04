#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$GameDll,
    [Parameter(Mandatory)][string]$Evidence
)
$ErrorActionPreference = 'Stop'
$GameDll = (Resolve-Path -LiteralPath $GameDll).Path
$Evidence = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Evidence)
if (Test-Path -LiteralPath $Evidence) { throw 'Use a new evidence directory.' }
[void][IO.Directory]::CreateDirectory($Evidence)
$env:TOPDOWN_PICKUP_SAVE = Join-Path $Evidence 'progress.msgpack'
$env:CGE_GRAPHICS_ADAPTER = 'hardware'
$env:CGE_D3D12_DEBUG_LAYER = '1'
$env:CGE_AUTOMATION_CURSOR = '0.27,0.54'

function Run-Game([string]$Name, [string]$InputSchedule, [int]$Frames = 65) {
    $env:CGE_AUTOMATION_FRAMES = [string]$Frames
    $env:CGE_AUTOMATION_INPUT = $InputSchedule
    $env:CGE_AUTOMATION_REPORT = Join-Path $Evidence "$Name.json"
    $env:CGE_AUTOMATION_CAPTURE = Join-Path $Evidence "$Name.png"
    $Start = @{
        FilePath = (Get-Command dotnet).Source
        ArgumentList = ('"' + $GameDll + '"')
        WorkingDirectory = Split-Path -Parent $GameDll
        WindowStyle = 'Hidden'
        PassThru = $true
        RedirectStandardOutput = Join-Path $Evidence "$Name.log"
        RedirectStandardError = Join-Path $Evidence "$Name.err"
    }
    $Program = Start-Process @Start
    if (!$Program.WaitForExit(90000)) {
        Stop-Process -Id $Program.Id -ErrorAction SilentlyContinue
        throw "$Name did not finish."
    }
    if ($Program.ExitCode -ne 0) { throw (Get-Content -Raw -LiteralPath $Start.RedirectStandardError) }
    $Report = Get-Content -Raw -LiteralPath $env:CGE_AUTOMATION_REPORT | ConvertFrom-Json
    if ($Report.frames -ne $Frames -or $Report.d3d12Errors -ne 0) { throw "$Name did not render cleanly." }
    [pscustomobject]@{
        Report = $Report
        Log = [string](Get-Content -Raw -LiteralPath $Start.RedirectStandardOutput)
        Diagnostics = Get-Content -Raw -LiteralPath $Start.RedirectStandardError
    }
}

$Title = Run-Game 'title' '' 8
if ($Title.Log -notmatch 'view=Title tick=\d+ score=0' -or $Title.Log -match 'view=Playing') {
    throw 'The game did not wait at the title screen.'
}
$NormalSave = $env:TOPDOWN_PICKUP_SAVE
$env:TOPDOWN_PICKUP_SAVE = Join-Path $Evidence 'pointer-settings.msgpack'
$Pointer = Run-Game 'pointer-settings' 'MouseLeft@2-10;MouseLeft@12-13;MouseLeft@16-24;MouseLeft@27-28' 32
$env:TOPDOWN_PICKUP_SAVE = $NormalSave
if ($Pointer.Log -notmatch 'view=Settings tick=(\d+) score=0 muted=False\s+TopDownPickup view=Title tick=\1 score=0 muted=True\s+TopDownPickup view=Playing' -or
    $Pointer.Log -match ' points=\d+ total=' -or
    [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $Evidence 'pointer-settings.msgpack'))) -ne 'lAIAAMM=') {
    throw 'Pointer-only menu navigation did not save the sound setting and start play.'
}
$Horizontal = @($Pointer.Report.focusPositions | ForEach-Object { if ($_ -and $_.Count -eq 3) { "$($_[0]),$($_[2])" } })
if ($Horizontal.Count -eq 0 -or ($Horizontal | Select-Object -Unique).Count -ne 1) {
    throw 'A menu press moved the player.'
}
$env:TOPDOWN_PICKUP_SAVE = Join-Path $Evidence 'gamepad-settings.msgpack'
$Gamepad = Run-Game 'gamepad' 'GamepadWest@2-3;GamepadNorth@4-5;GamepadWest@6-7;GamepadSouth@8-9;GamepadLeftX=0.8@10-34;GamepadStart@14-15;GamepadStart@22-23' 38
$env:TOPDOWN_PICKUP_SAVE = $NormalSave
$PadPause = [regex]::Match($Gamepad.Log,'playback=Paused tick=(\d+)')
$PadResume = [regex]::Match($Gamepad.Log,'playback=Running tick=(\d+)')
if ($Gamepad.Log -notmatch 'view=Settings tick=(\d+) score=0 muted=False\s+TopDownPickup view=Title tick=\1 score=0 muted=True\s+TopDownPickup view=Playing' -or
    !$PadPause.Success -or !$PadResume.Success -or $PadPause.Groups[1].Value -ne $PadResume.Groups[1].Value -or
    [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $Evidence 'gamepad-settings.msgpack'))) -ne 'lAIAAMM=') {
    throw 'Gamepad-only settings, start, or pause did not complete.'
}
$PadPositions = $Gamepad.Report.focusPositions
if ($PadPositions[7].Count -ne 3 -or $PadPositions[31].Count -ne 3 -or $PadPositions[31][0]-$PadPositions[7][0] -lt 0.25) {
    throw 'The gamepad stick did not move the player along the R axis.'
}
if ($PadPositions[15..20] | Where-Object { ($_ -join ',') -ne ($PadPositions[15] -join ',') }) {
    throw 'The player moved while the gamepad stick was held during pause.'
}
$Keyboard = Run-Game 'keyboard-move' 'VK_0D@2-3;D@5-22' 26
$KeyPositions = $Keyboard.Report.focusPositions
if ($KeyPositions[3].Count -ne 3 -or $KeyPositions[21].Count -ne 3 -or $KeyPositions[21][0]-$KeyPositions[3][0] -lt 0.25) {
    throw 'The keyboard did not move the player along the same R axis as the stick.'
}
$Still = Run-Game 'paused' 'VK_0D@2-3;MouseLeft@4-17;VK_1B@8-9' 18
if ($Still.Log -notmatch 'playback=Paused tick=\d+' -or $Still.Log -match ' points=\d+ total=') {
    throw 'Pause-only run did not stop before the first pickup.'
}
$Played = Run-Game 'played' 'VK_0D@2-3;MouseLeft@4-55;VK_1B@8-9;VK_1B@20-21'
$PauseTick = [regex]::Match($Played.Log, 'playback=Paused tick=(\d+)')
$ResumeTick = [regex]::Match($Played.Log, 'playback=Running tick=(\d+)')
if (!$PauseTick.Success -or !$ResumeTick.Success -or $PauseTick.Groups[1].Value -ne $ResumeTick.Groups[1].Value) {
    throw 'Fixed simulation ticks advanced during the pause or playback did not resume.'
}
$Positions = $Played.Report.focusPositions
$PausedPosition = $Positions[10] -join ','
if ($Positions[10..18] | Where-Object { ($_ -join ',') -ne $PausedPosition }) {
    throw 'The character moved during the pause.'
}
if (($Positions[30] -join ',') -eq $PausedPosition -or $Played.Log -notmatch 'points=25 total=35') {
    throw 'Resume did not allow the player to collect both pickups.'
}
$LastView = ($Played.Log -split '\r?\n' | Where-Object { $_ -match '^TopDownPickup view=' } | Select-Object -Last 1)
if ($LastView -notmatch 'view=Results tick=\d+ score=35') {
    throw 'The results screen did not stay visible after the gameplay click ended.'
}

$AfterSave = Get-FileHash -LiteralPath $env:TOPDOWN_PICKUP_SAVE
$Restored = Run-Game 'restored' 'VK_0D@2-3;MouseLeft@4-55'
if ($Restored.Log -notmatch 'restored=35 mask=3' -or $Restored.Log -match ' points=\d+ total=') {
    throw 'Restart did not restore score and consumed pickups without collecting them again.'
}
if ($Restored.Report.renderObjectCounts[-1] -ne $Played.Report.renderObjectCounts[-1]) {
    throw 'Restored pickups are still visible.'
}
if ((Get-FileHash -LiteralPath $env:TOPDOWN_PICKUP_SAVE).Hash -ne $AfterSave.Hash) {
    throw 'The replay unexpectedly changed the saved progress.'
}

$env:TOPDOWN_PICKUP_SAVE = Join-Path $Evidence 'invalid.msgpack'
[IO.File]::WriteAllBytes($env:TOPDOWN_PICKUP_SAVE, [byte[]]@(0x93, 0x63, 0x23, 0x03))
$InvalidSave = Get-FileHash -LiteralPath $env:TOPDOWN_PICKUP_SAVE
$Unsupported = Run-Game 'unsupported-version' 'VK_0D@2-3;MouseLeft@4-55'
if ($Unsupported.Log -notmatch 'points=25 total=35' -or $Unsupported.Log -match 'restored=' -or
    $Unsupported.Diagnostics -notmatch 'Unknown pickup progress version' -or
    (Get-FileHash -LiteralPath $env:TOPDOWN_PICKUP_SAVE).Hash -ne $InvalidSave.Hash) {
    throw 'An unsupported save was accepted or overwritten.'
}

$env:TOPDOWN_PICKUP_SAVE = Join-Path $Evidence 'sound-on.msgpack'
$SoundOn = Run-Game 'sound-on' 'F@2-3;F@6-7;VK_0D@8-9;MouseLeft@10-61' 72
$env:TOPDOWN_PICKUP_SAVE = Join-Path $Evidence 'muted.msgpack'
$Muted = Run-Game 'muted' 'F@2-3;M@4-5;F@6-7;VK_0D@8-9;MouseLeft@10-61' 72
if ($Muted.Log -notmatch 'view=Settings tick=(\d+) score=0 muted=False\s+TopDownPickup view=Title tick=\1 score=0 muted=True' -or
    $Muted.Log -notmatch 'points=25 total=35' -or $SoundOn.Log -notmatch 'points=25 total=35' -or
    $SoundOn.Report.audioStarted - $Muted.Report.audioStarted -ne 2) {
    throw 'Muting did not suppress the two pickup sounds.'
}
$MutedRestored = Run-Game 'muted-restored' 'F@2-3' 8
if ($MutedRestored.Log -notmatch 'restored=35 mask=3 muted=True' -or
    $MutedRestored.Log -notmatch 'view=Settings tick=\d+ score=35 muted=True') {
    throw 'The pickup sound setting was not restored.'
}

$env:TOPDOWN_PICKUP_SAVE = Join-Path $Evidence 'legacy.msgpack'
[IO.File]::WriteAllBytes($env:TOPDOWN_PICKUP_SAVE, [byte[]]@(0x93, 0x01, 0x23, 0x03))
$LegacySave = Get-FileHash -LiteralPath $env:TOPDOWN_PICKUP_SAVE
$Legacy = Run-Game 'legacy-version' '' 8
if ($Legacy.Log -notmatch 'restored=35 mask=3 muted=False' -or
    (Get-FileHash -LiteralPath $env:TOPDOWN_PICKUP_SAVE).Hash -ne $LegacySave.Hash) {
    throw 'Version 1 progress was not preserved with the default sound setting.'
}

[pscustomobject]@{
    PauseTick = [int]$PauseTick.Groups[1].Value
    ResumeTick = [int]$ResumeTick.Groups[1].Value
    RestoredScore = 35
    TitleAndResults = $true
    SettingsOpenedFromTitle = $true
    PointerOnlySettings = $true
    GamepadSettingsAndMovement = $true
    KeyboardMovement = $true
    RecollectedPickups = 0
    UnsupportedVersionPreserved = $true
    MuteSettingRestored = $true
    Version1Preserved = $true
} | ConvertTo-Json | Tee-Object -FilePath (Join-Path $Evidence 'result.json')
