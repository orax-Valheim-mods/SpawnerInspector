<#
.SYNOPSIS
    Generates a command file for the BatchBuild mod (command: build -f <file>).

.DESCRIPTION
    The script takes -OutFile (required; a relative path is written next to this
    script) and -CenterX/-CenterY/-CenterZ (optional; the Name=Value form, e.g.
    CenterX=520.32, works too). Everything else is set in the configuration block
    below: prefabs, radii, steps and per-group offsets.
      - two marker pieces on the center (piece_bpcenterpointinstance and
        piece_bpsnappointinstance), written just after the !offset_* lines;
      - a 3-piece block (piece_brazierceiling01 + 2 stone_wall_1x1) repeated in a
        circle around the player, the brazier at BrazierRadius - BrazierInset
        (0.5 m outside the wall ring with the current -0.5);
      - an inner circle of one wood_floor_1x1 per step, with its own radius;
      - a circle of wood_pole_log that hugs the braziers: it bulges outward around
        each one so that a pole center never enters the 1.4 m burn area around a
        brazier, and dips back between braziers;
      - a pole at each junction, where two burn areas meet, with its own height
        and Y rotation ($MeetPole*); a second one can stand on the same angle
        with its own settings ($MeetPole2*);
      - a circle of wood_floor_1x1 under that pole ring: the floors follow the
        bulged path, with their own step ($PathFloorStep) and their own distance
        from the burn area ($PathFloorClearMargin);
      - a circle of wood_roof_ocorner_45.
    The circles are centered on the player by default: coordinates use {x} {y} {z}.
    $CenterX/$CenterY/$CenterZ place that center elsewhere in absolute coordinates
    (the ones shown by the in-game pos command); those values are written once at the
    top of the file as !offset_x = -({x}) + 520.32 / !offset_z = -({z}) - 839.86, so
    every position stays relative to the player and the build still lands on that center.

.EXAMPLE
    .\generate-farm-greydwarfs.ps1 -OutFile out.txt

.EXAMPLE
    .\generate-farm-greydwarfs.ps1 CenterX=520.32 CenterZ=-839.86 -OutFile out.txt

.EXAMPLE
    .\generate-farm-greydwarfs.ps1 -OutFile ..\out.txt -CenterX 120 -CenterY 35 -CenterZ -480
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    # File to write. Required: a relative path is written next to this script.
    [Parameter(Mandatory = $true)]
    [string]$OutFile,

    # Structure center: {x}/{y}/{z} (player) or an absolute coordinate.
    [string]$CenterX = '{x}',
    [string]$CenterY = '{y}',
    [string]$CenterZ = '{z}',

    # "Name=Value" form (e.g. CenterX=520.32 CenterZ=-839.86), in addition to -Name Value.
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs = @()
)

# ============================================================================
# Configuration: edit these to change what is built.
# An empty prefab ('') means the group is not built: no line is written for it.
# ============================================================================

# Write the angle column as an exact xFunc expression ("360*13/14") instead of a
# 3-decimal number, so no angle is ever rounded. The mod parses each numeric
# column as a float and falls back to xFunc when it is not one, so an expression
# is evaluated in game; it must not contain spaces (columns are split on them).
# $false writes plain 3-decimal numbers everywhere.
$ExactAngles = $true

# Braziers: base radius, angular step (degrees), inset subtracted from the
# radius: positive pulls the brazier toward the center, negative pushes it out
# (-0.5 writes 2.5 m, 0.5 m outside the walls).
$BrazierRadius = 2.0
$BrazierStep = 30
$BrazierInset = -0.5

# Walls: radius, angular step (degrees).
$WallRadius = 2.0
$WallStep = 30

# Keep-out radius around each brazier, in meters. 1.4 m is the ground trace of
# the burning area for a greydwarf: 0.6 m brazier AoE + 0.4 m half body width
# (the "Show creature burn areas" radius). Poles that would fall inside this
# circle are pushed radially outward until they clear it.
$BrazierClearRadius = 1.4

# Extra distance kept from the burn line, in meters. 0 puts the pole center
# exactly on the 1.4 m line (the 0.4 x 0.4 m pole overlaps it by 0.2 m on each
# side); 0.2 (half a pole) keeps the whole footprint out of it.
$PoleClearMargin = 0.2

# Inner floor circle: radius, angular step (0 = same step as the block circle).
$InnerRadius = 1.5
$InnerStep = 30.0

# Poles circle: base radius, angular step (degrees). The base radius is the
# brazier ring, but the keep-out zone pushes every pole out to BrazierClearRadius
# + PoleClearMargin from the nearest brazier center (1.6 m with the defaults), so
# the ring runs at 3.878-4.100 m here and only comes back in between braziers.
# Lowering the base radius does nothing once the keep-out pushes a pole out.
$PoleRadius = 2.5
$PoleStep = 2.8125

# Roof corner circle: radius, angular step (degrees).
$RoofRadius = 1.5
$RoofStep = 60.0

# Prefab of each group of pieces.
$BrazierPrefab = 'piece_brazierceiling01'
$WallPrefab = 'stone_wall_1x1'
$InnerFloorPrefab = 'wood_floor_1x1'
$PolePrefab = 'wood_pole_log_4'
$RoofPrefab = 'wood_roof_ocorner_45'

# Brazier (center of each block).
$BrazierOffsetX = 0.0
$BrazierOffsetY = 0.0
$BrazierOffsetZ = 0.0

# Lower wall of each block.
$WallLowerOffsetX = 0.0
$WallLowerOffsetY = 0.5
$WallLowerOffsetZ = 0.0

# Upper wall of each block.
$WallUpperOffsetX = 0.0
$WallUpperOffsetY = 1.5
$WallUpperOffsetZ = 0.0

# Inner floor circle.
$InnerFloorOffsetX = 0.0
$InnerFloorOffsetY = 0.0
$InnerFloorOffsetZ = 0.0

# Pole circle.
$PoleOffsetX = 0.0
$PoleOffsetY = 1.0
$PoleOffsetZ = 0.0

# Floor circle under the outer pole ring: the floors follow the same bulged path
# as the poles. It has its own offsets (Y raises or lowers the whole ring).
$PathFloorPrefab = 'wood_floor_1x1'

# Angular step of the floor circle, in degrees: it sets how many floors there are
# (Round(360 / step)). 0 = one floor per pole, exactly on the pole angles; any
# other value spaces the floors evenly and keeps the bulged radius at its own
# angles. On this path 8 gives 45 floors of about 0.63 m each, 15 gives 24
# floors of about 1.19 m each.
$PathFloorStep = 8

# Extra distance kept between a floor and the burn line, in meters (the floor side
# of $PoleClearMargin). 0 = exactly on the pole path; 0.5 (half a floor) keeps the
# 1x1 footprint out of the 1.4 m line; 0.7 clears its corners too.
$PathFloorClearMargin = 0.7
$PathFloorOffsetX = 0.0
$PathFloorOffsetY = 0.0
$PathFloorOffsetZ = 0.0

# Pole at each junction between two braziers (where their keep-out circles meet).
# Radius is an offset along the radius from that meeting point, in meters:
# positive moves the pole away from the center, negative toward it, 0 keeps it
# exactly on the intersection (3.878 m with the defaults, so 3.778 m with -0.1).
# OffsetY moves it up/down; along the circle it uses $PoleOffsetZ; AngleY turns it
# around the Y axis.
$MeetPoleRadius = -0.1
$MeetPoleOffsetY = 2.0

# Fixed Y rotation of the junction poles, in degrees (written as the ang_y column).
$MeetPoleAngleY = 45.0

# Second pole at each junction, on the same angle as the one above. It has its own
# radius offset, height and Y rotation, so the two can sit at different distances
# from the meeting point, at different heights, with different orientations.
$MeetPole2Radius = -0.1
$MeetPole2OffsetY = 2.0

# Fixed Y rotation of the second junction poles, in degrees (ang_y column).
$MeetPole2AngleY = 0.0

# Remove the ring pole closest to each junction angle, so only the junction pole
# stands there: the two sit 0.10-0.14 m apart and read as a single pole in game.
# $true leaves the junction pole alone on that angle, $false keeps both pieces.
$SkipRingPoleAtJunction = $true

# Roof corner circle.
$RoofOffsetX = 0.0
$RoofOffsetY = 1.5
$RoofOffsetZ = 0.0

# Fixed Y rotation of the roof corners, in degrees (written as the ang_y column).
$RoofAngleY = 225.0

# Write two marker pieces at the center, after the !offset_* lines:
#   piece_bpcenterpointinstance {x} {y} {z}
#   piece_bpsnappointinstance {x} {y} {z}
# They are plain "prefab px py pz" lines (no rotation), so the mod only needs the
# position. The offsets are applied to them too, so {x} {y} {z} lands on the center.
$CenterMarkers = $true

# ============================================================================
# Generation: nothing to edit below.
# ============================================================================

$ErrorActionPreference = 'Stop'
$inv = [System.Globalization.CultureInfo]::InvariantCulture

# Center in the Name=Value form (CenterX=520.32 CenterZ=-839.86).
# $OutFile is a mandatory parameter, so it is always passed as -OutFile.
foreach ($arg in $ExtraArgs) {
    if ($arg -notmatch '^(?<name>[A-Za-z_][A-Za-z0-9_]*)=(?<value>.*)$') {
        throw "Unrecognized argument: '$arg' (expected Name=Value, for example CenterX=520.32, or -CenterX 520.32)"
    }

    switch ($matches['name'].ToLowerInvariant()) {
        'centerx' { $CenterX = $matches['value'] }
        'centery' { $CenterY = $matches['value'] }
        'centerz' { $CenterZ = $matches['value'] }
        default   { throw "Unknown parameter: '$($matches['name'])' (Name=Value form accepts CenterX, CenterY, CenterZ)" }
    }
}

# Readable number without a decimal comma (the game parses with the invariant culture).
function Fmt([double]$value) {
    return $value.ToString('0.###', $inv)
}

# "{x}", "{x}+4", "{y}+0.5", ...
function Off([string]$axis, [double]$delta) {
    if ($delta -eq 0) { return "{$axis}" }
    return "{$axis}+" + (Fmt $delta)
}

# Axis base: "{x}" (player) or an absolute number, normalized to text without a comma.
function Base([string]$value, [string]$axis) {
    if ([string]::IsNullOrWhiteSpace($value)) { return "{$axis}" }

    $v = $value.Trim()
    if ($v -match '^\{[a-zA-Z]+\}$') { return $v.ToLowerInvariant() }

    $num = 0.0
    $ok = [double]::TryParse($v, [System.Globalization.NumberStyles]::Float, $inv, [ref]$num)
    if (-not $ok) {
        $ok = [double]::TryParse($v, [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::CurrentCulture, [ref]$num)
    }
    if (-not $ok) {
        throw "Invalid $axis coordinate: '$value' (expected a number, or {x}/{y}/{z} for the player)"
    }

    return (Fmt $num)
}

function Steps([double]$step) {
    if ($step -le 0) { throw "The step must be strictly positive (got: $step)" }
    return [int][Math]::Round(360.0 / $step)
}

# Even step that closes the circle: 360 / count. A step that does not divide 360
# (e.g. 16.875) would otherwise leave a wider gap between the last piece and the first.
function EvenStep([double]$step) {
    return 360.0 / (Steps $step)
}

# Angle as written in the file: a plain number when 3 decimals hold it exactly,
# an xFunc expression otherwise. The angle of an i-th piece is 360 * i / count,
# so the smallest denominator d with degrees * d / 360 whole gives the exact
# expression: "360*1/7", "360*13/14", ...
function AngleText([double]$degrees) {
    $plain = Fmt $degrees
    if (-not $ExactAngles) { return $plain }
    if ([math]::Abs([double]::Parse($plain, $inv) - $degrees) -lt 1e-9) { return $plain }

    for ($d = 2; $d -le 7200; $d++) {
        $k = $degrees * $d / 360.0
        $whole = [math]::Round($k)
        if ([math]::Abs($k - $whole) -lt 1e-9 -and $whole -ne 0) {
            return "360*$([long]$whole)/$d"
        }
    }

    return $plain
}

# Inner circle step: 0 = aligned with the main circle.
if ($InnerStep -le 0) {
    $InnerStep = $BrazierStep
}

$cx = Base $CenterX 'x'
$cy = Base $CenterY 'y'
$cz = Base $CenterZ 'z'

# Positions stay relative to the player; a fixed center is written once, as an offset.
$point = '{x} {y} {z}'

$brazierRadius = $BrazierRadius - $BrazierInset

# One prefab line: coordinates are relative to the player, rotation is the point {x} {y} {z}.
# An empty prefab ('') means the group is not built: no line is written for it.
function Piece([string]$prefab, [double]$dx, [double]$dy, [double]$dz, [string]$angle, [double]$angY = 0) {
    if ([string]::IsNullOrWhiteSpace($prefab)) { return $null }
    $ry = Fmt $angY
    return "$prefab $(Off 'x' $dx) $(Off 'y' $dy) $(Off 'z' $dz) 0 $ry 0 $point 0 1 0 $angle"
}

function AddPiece($target, [string]$prefab, [double]$dx, [double]$dy, [double]$dz, [string]$angle, [double]$angY = 0) {
    $line = Piece $prefab $dx $dy $dz $angle $angY
    if ($line) { $target.Add($line) }
}

$lines = New-Object System.Collections.Generic.List[string]

# --- Center: !offset_* header ---------------------------------------------
# The mod reads these before any prefab line, then adds them to every position.
# -({x}) cancels the player position, so {x}+4 lands at a fixed world coordinate.
# The parentheses matter: the mod evaluates the expression with xFunc, which reads
# "--839.9" (negative player coordinate) as 838.9 instead of 839.9.
function AxisOffset([string]$ref, [string]$value) {
    if ($value.StartsWith('{')) { return $null }

    $n = [double]::Parse($value, $inv)
    if ($n -eq 0) { return "-({$ref})" }

    $abs = Fmt ([math]::Abs($n))
    if ($n -lt 0) { return "-({$ref}) - $abs" }
    return "-({$ref}) + $abs"
}

foreach ($axis in @(@('x', $cx), @('y', $cy), @('z', $cz))) {
    $expr = AxisOffset $axis[0] $axis[1]
    if ($expr) { $lines.Add("!offset_$($axis[0]) = $expr") }
}
if ($lines.Count -gt 0) { $lines.Add('') }

# --- Center markers -------------------------------------------------------
# Center point and snap point on the build center, so the build can be found and
# snapped to later. The position is written as {x} {y} {z}, never as a number: the
# !offset_* lines are added to every position, including these, so {x}+offset_x is
# the center. A number here would get the offset added twice.
if ($CenterMarkers) {
    $lines.Add("piece_bpcenterpointinstance $point")
    $lines.Add("piece_bpsnappointinstance $point")
    $lines.Add('')
}

# --- Braziers, in a circle ------------------------------------------------
$brazierCount = Steps $BrazierStep
$brazierAngle = EvenStep $BrazierStep

for ($i = 0; $i -lt $brazierCount; $i++) {
    $angle = AngleText ($i * $brazierAngle)
    AddPiece $lines $BrazierPrefab ($brazierRadius + $BrazierOffsetX) $BrazierOffsetY $BrazierOffsetZ $angle
}

$lines.Add('')

# --- Walls, in their own circle -------------------------------------------
$wallCount = Steps $WallStep
$wallAngle = EvenStep $WallStep

for ($i = 0; $i -lt $wallCount; $i++) {
    $angle = AngleText ($i * $wallAngle)
    AddPiece $lines $WallPrefab ($WallRadius + $WallLowerOffsetX) $WallLowerOffsetY $WallLowerOffsetZ $angle
    AddPiece $lines $WallPrefab ($WallRadius + $WallUpperOffsetX) $WallUpperOffsetY $WallUpperOffsetZ $angle
}

$lines.Add('')

# --- Inner circle: 1 floor per step --------------------------------------
$innerCount = Steps $InnerStep
$innerAngle = EvenStep $InnerStep

for ($i = 0; $i -lt $innerCount; $i++) {
    $angle = AngleText ($i * $innerAngle)
    AddPiece $lines $InnerFloorPrefab ($InnerRadius + $InnerFloorOffsetX) $InnerFloorOffsetY $InnerFloorOffsetZ $angle
}

$lines.Add('')

# --- Poles: in a circle, bulging around each brazier ----------------------
$poleCount = Steps $PoleStep
$poleAngle = EvenStep $PoleStep

# Keep-out zones: one per brazier, at the angle and radius the block circle uses.
# A pole that would land inside a zone keeps its angle and moves to the first
# radius at which it is exactly $brazierClearance away from that brazier center
# (burn line + $PoleClearMargin), so the circle bends outward around the brazier
# instead of running through it.
$brazierClearance = $BrazierClearRadius + $PoleClearMargin
$brazierZones = @()
if (-not [string]::IsNullOrWhiteSpace($BrazierPrefab) -and $brazierClearance -gt 0) {
    $zoneRadius = $brazierRadius + $BrazierOffsetX

    for ($i = 0; $i -lt $brazierCount; $i++) {
        $brazierZones += [pscustomobject]@{ Angle = $i * $brazierAngle; Radius = $zoneRadius }
    }
}

# Ring poles that sit at a junction angle: the junction pole stands there too, so
# the ring piece is dropped instead of overlapping it. The closest ring angle wins,
# because the steps of the two circles rarely line up exactly.
$skipPole = @{}
if ($SkipRingPoleAtJunction -and $brazierZones.Count -ge 2 -and -not [string]::IsNullOrWhiteSpace($PolePrefab)) {
    foreach ($zone in $brazierZones) {
        $meet = $zone.Angle + $brazierAngle / 2.0
        $skipPole[[int][math]::Round($meet / $poleAngle) % $poleCount] = $true
    }
}

# Smallest radius (>= $radius) at this angle that clears every brazier zone.
# $clearance is the distance kept from each brazier center: the pole margin by
# default, a different one for the floor ring.
function ClearRadius([double]$angleDeg, [double]$radius, $clearance = $null) {
    if ($null -eq $clearance) { $clearance = $brazierClearance }
    $clearanceSquared = $clearance * $clearance

    foreach ($zone in $brazierZones) {
        $delta = ((($angleDeg - $zone.Angle) % 360) + 360) % 360
        if ($delta -gt 180) { $delta = 360 - $delta }
        $rad = $delta * [math]::PI / 180.0

        # Distance from the zone center to the radial line: if it already clears
        # the zone, no radius on this angle can be inside it.
        $perp = $zone.Radius * [math]::Sin($rad)
        if ($perp * $perp -ge $clearanceSquared) { continue }

        # Second intersection of the radial line with the keep-out circle.
        $exit = $zone.Radius * [math]::Cos($rad) + [math]::Sqrt($clearanceSquared - $perp * $perp)
        if ($exit -gt $radius) { $radius = $exit }
    }

    return $radius
}

$polePath = @()
for ($i = 0; $i -lt $poleCount; $i++) {
    if ($skipPole.ContainsKey($i)) { continue }
    $degrees = $i * $poleAngle
    $angleText = AngleText $degrees
    $radius = ClearRadius $degrees ($PoleRadius + $PoleOffsetX)
    AddPiece $lines $PolePrefab $radius $PoleOffsetY $PoleOffsetZ $angleText
    $polePath += [pscustomobject]@{ Radius = $radius; Angle = $angleText; AngleDeg = $degrees; Shift = 0.0 }
}

# --- Poles: one where two braziers' keep-out circles meet ------------------
# The two circles meet on the radial line halfway between two braziers: that is
# where one bulge ends and the next one starts. A pole is placed exactly there,
# so the ring has a clean corner and the gap between the two arcs is closed.
# ClearRadius gives that meeting point (the second intersection of the radial
# line with either circle), so the pole clears both braziers by the same margin.
# Every junction gets its pole, even when a ring pole sits on the same angle:
# the ring pole is at PoleOffsetY, this one at MeetPoleOffsetY, so it is not a
# duplicate and the corner would be left empty without it.
if ($brazierZones.Count -ge 2) {
    for ($i = 0; $i -lt $brazierZones.Count; $i++) {
        $meetAngle = $brazierZones[$i].Angle + $brazierAngle / 2.0
        $meetText = AngleText $meetAngle
        # Meeting point of the two circles, plus the offset along the radius
        # (negative moves toward the center, never past it).
        $meetBase = ClearRadius $meetAngle ($PoleRadius + $PoleOffsetX)
        $meetRadius = $meetBase + $MeetPoleRadius
        if ($meetRadius -lt 0) { $meetRadius = 0 }
        AddPiece $lines $PolePrefab $meetRadius $MeetPoleOffsetY $PoleOffsetZ $meetText $MeetPoleAngleY
        # Second junction pole: same angle, own radius offset, height and rotation.
        $meet2Radius = $meetBase + $MeetPole2Radius
        if ($meet2Radius -lt 0) { $meet2Radius = 0 }
        AddPiece $lines $PolePrefab $meet2Radius $MeetPole2OffsetY $PoleOffsetZ $meetText $MeetPole2AngleY
        $polePath += [pscustomobject]@{ Radius = $meetRadius; Angle = $meetText; AngleDeg = $meetAngle; Shift = $meetRadius - $meetBase }
    }
}

$lines.Add('')

# --- Floors following the pole ring ---------------------------------------
# With $PathFloorStep = 0 the floors use the angles of the poles just written and
# keep the pole's radial shift (junction offset); with a step > 0 they get their
# own even angles. Both modes follow the bulged path and push each radius out by
# their own margin ($PathFloorClearMargin). Empty prefab: no line is written.
$floorClearance = $BrazierClearRadius + $PathFloorClearMargin

if ($PathFloorStep -gt 0) {
    # Own step: even angles, bulged radius recomputed at each of them.
    $floorCount = Steps $PathFloorStep
    $floorAngle = EvenStep $PathFloorStep

    for ($i = 0; $i -lt $floorCount; $i++) {
        $degrees = $i * $floorAngle
        $radius = ClearRadius $degrees ($PoleRadius + $PoleOffsetX) $floorClearance
        AddPiece $lines $PathFloorPrefab ($radius + $PathFloorOffsetX) $PathFloorOffsetY $PathFloorOffsetZ (AngleText $degrees)
    }
}
else {
    # Same angles as the poles, keeping their radial shift (junction offset).
    foreach ($path in $polePath) {
        $radius = (ClearRadius $path.AngleDeg ($PoleRadius + $PoleOffsetX) $floorClearance) + $path.Shift
        AddPiece $lines $PathFloorPrefab ($radius + $PathFloorOffsetX) $PathFloorOffsetY $PathFloorOffsetZ $path.Angle
    }
}

$lines.Add('')

# --- Roof corners: in a circle --------------------------------------------
$roofCount = Steps $RoofStep
$roofAngle = EvenStep $RoofStep

for ($i = 0; $i -lt $roofCount; $i++) {
    $angle = AngleText ($i * $roofAngle)
    AddPiece $lines $RoofPrefab ($RoofRadius + $RoofOffsetX) $RoofOffsetY $RoofOffsetZ $angle $RoofAngleY
}

# --- Write -----------------------------------------------------------------
# A relative -OutFile goes next to this script, whatever the PowerShell location
# is; an absolute path is used as given. The full path is printed at the end.
if (-not [System.IO.Path]::IsPathRooted($OutFile)) {
    $OutFile = Join-Path $PSScriptRoot $OutFile
}
$OutFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)

$text = ($lines -join [Environment]::NewLine) + [Environment]::NewLine
$encoding = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($OutFile, $text, $encoding)

$count = ($lines | Where-Object { $_ -ne '' }).Count

# Counts actually written, per prefab (a group with an empty prefab is absent).
$byPrefab = [ordered]@{}
foreach ($line in $lines) {
    if (-not $line -or $line.StartsWith('!')) { continue }
    $name = ($line -split ' ', 2)[0]
    if ($byPrefab.Contains($name)) { $byPrefab[$name]++ } else { $byPrefab[$name] = 1 }
}
$summary = @()
foreach ($name in $byPrefab.Keys) { $summary += "$($byPrefab[$name]) $name" }

Write-Host "Wrote $OutFile`: $count lines ($($summary -join ' + ')), center $cx $cy $cz."
