# Draws docs\img\header.svg, the moving panel at the top of the README. It goes through three of our presets
# with their real settings. Letters become outlines, because a picture on GitHub can't use the reader's fonts.
param([string]$Out = "$PSScriptRoot\..\docs\img\header.svg")

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase

# From presets\Humbuckers.txt. Lights: booster, mod, fx, delay, reverb.
$presets = @(
    @{ Name = 'CLEAN'; Knobs = 34, 70, 50, 52, 58, 50; Lights = 0, 1, 1, 0, 1 }
    @{ Name = 'BLUES'; Knobs = 56, 42, 52, 62, 54, 46; Lights = 0, 0, 0, 0, 1 }
    @{ Name = 'METAL'; Knobs = 60, 27, 52, 50, 60, 50; Lights = 1, 0, 0, 0, 1 }
)
$loop = 9.6                             # seconds, all three together
$changes = 1.6, 4.8, 8.0                # when the next preset comes in

$ivory = '#F2EFE8'; $dark = '#151413'; $green = '#2FD46A'
$css = New-Object Text.StringBuilder
$svg = New-Object Text.StringBuilder

function Num([double]$n) { [math]::Round($n, 2).ToString([cultureinfo]::InvariantCulture) }
function Draw([string]$line) { [void]$svg.AppendLine($line) }

# One line of text, centred on $x, standing on $y.
function Text([string]$text, [double]$size, [double]$x, [double]$y, [string]$fill) {
    $font = New-Object Windows.Media.Typeface (New-Object Windows.Media.FontFamily 'Bahnschrift'), 'Normal', 'Bold', 'Condensed'
    $line = New-Object Windows.Media.FormattedText $text, ([cultureinfo]::InvariantCulture), 'LeftToRight', $font, $size, ([Windows.Media.Brushes]::Black)
    $at = New-Object Windows.Point ($x - $line.Width / 2), ($y - $line.Baseline)
    $path = [Windows.Media.PathGeometry]::CreateFromGeometry($line.BuildGeometry($at)).ToString([cultureinfo]::InvariantCulture)
    $path = [regex]::Replace($path.Substring(2), '-?\d+(\.\d+)?', { param($m) Num $m.Value }).Replace(',', ' ')
    "<path fill=`"$fill`" d=`"$path`"/>"
}

# An animation: pairs of a second and what the style is then. Whatever lies between is eased.
function Animate([string]$name, [object[]]$steps) {
    $frames = foreach ($s in $steps) { "$(Num ($s[0] / $loop * 100))%{$($s[1])}" }
    [void]$css.AppendLine("@keyframes $name{$($frames -join '')}")
    [void]$css.AppendLine(".$name{animation:$name ${loop}s cubic-bezier(.45,0,.15,1) infinite}")
}

# The same for something that has one value for each preset.
function Follow([string]$name, [string[]]$styles, [double]$delay, [double]$length) {
    $steps = @(, @(0, $styles[0]))
    foreach ($i in 0..2) {
        $steps += , @(($changes[$i] + $delay), $styles[$i])
        $steps += , @(($changes[$i] + $delay + $length), $styles[($i + 1) % 3])
    }
    Animate $name ($steps + , @($loop, $styles[0]))
}

# ---- the metal ----
$random = New-Object Random 7
$grain = -join (1..900 | ForEach-Object { "M$(Num ($random.NextDouble() * 120)) $(Num ($random.NextDouble() * 120))h.1" })
$lobes = -join (0..7 | ForEach-Object {
        $a = ($_ * 45 - 13) * [math]::PI / 180; $b = ($_ * 45 + 13) * [math]::PI / 180; $c = ($_ * 45 + 32) * [math]::PI / 180
        "$(if ($_) { 'L' } else { 'M' })$(Num (39 * [math]::Sin($a))) $(Num (-39 * [math]::Cos($a)))" +
        "A39 39 0 0 1 $(Num (39 * [math]::Sin($b))) $(Num (-39 * [math]::Cos($b)))" +
        "A8 8 0 0 0 $(Num (39 * [math]::Sin($c))) $(Num (-39 * [math]::Cos($c)))" }) + 'z'

Draw @"
<defs>
<linearGradient id="metal" x2="0" y2="1"><stop stop-color="#262423"/><stop offset="1" stop-color="#1A1918"/></linearGradient>
<path id="bumps" d="$grain" fill="none" stroke-width="1.1" stroke-linecap="round"/>
<pattern id="grain" width="120" height="120" patternUnits="userSpaceOnUse"><use href="#bumps" x=".6" y=".7" stroke="#000" stroke-opacity=".5"/><use href="#bumps" stroke="#fff" stroke-opacity=".09"/></pattern>
<radialGradient id="shade"><stop offset=".62" stop-color="#000" stop-opacity=".75"/><stop offset="1" stop-color="#000" stop-opacity="0"/></radialGradient>
<linearGradient id="light" x2="0" y2="1"><stop stop-color="#fff" stop-opacity=".2"/><stop offset=".6" stop-color="#fff" stop-opacity="0"/><stop offset=".6" stop-color="#000" stop-opacity="0"/><stop offset="1" stop-color="#000" stop-opacity=".25"/></linearGradient>
<radialGradient id="glow"><stop offset=".3" stop-color="$green" stop-opacity=".45"/><stop offset=".55" stop-color="$green" stop-opacity=".14"/><stop offset="1" stop-color="$green" stop-opacity="0"/></radialGradient>
<radialGradient id="lamp" cx=".4" cy=".35"><stop stop-color="#D6FFE3"/><stop offset=".45" stop-color="$green"/><stop offset="1" stop-color="#1C9A4A"/></radialGradient>
<clipPath id="plate"><rect x="32" y="30" width="224" height="70" rx="6"/></clipPath>
<g id="cap"><path d="$lobes" fill="#1D1C1B" stroke="#fff" stroke-opacity=".16"/><circle r="31.5" fill="#242321" stroke="#000" stroke-opacity=".5"/></g>
</defs>
<rect width="840" height="292" rx="14" fill="url(#metal)"/>
<rect width="840" height="292" rx="14" fill="url(#grain)"/>
"@

# ---- the name of the preset ----
Draw "<rect x=`"32`" y=`"33.5`" width=`"224`" height=`"70`" rx=`"6`" fill=`"#000`" fill-opacity=`".55`"/>"
Draw "<g class=`"press`"><rect x=`"32`" y=`"30`" width=`"224`" height=`"70`" rx=`"6`" fill=`"$ivory`"/><g clip-path=`"url(#plate)`">"
foreach ($i in 0..2) {
    $style = if ($i) { ' transform="translate(0 70)"' }
    Draw "<g class=`"name$i`"$style>$(Text $presets[$i].Name 56 144 85 $dark)</g>"
}
Draw '</g></g>'
$here = 'transform:translateY(0)'; $above = 'transform:translateY(-70px)'; $below = 'transform:translateY(70px)'
$roll = .42
Animate 'name0' @((0, $here), ($changes[0], $here), (($changes[0] + $roll), "$above;animation-timing-function:step-end"), ($changes[2], $below), (($changes[2] + $roll), $here), ($loop, $here))
foreach ($i in 1, 2) {
    $in = $changes[$i - 1]; $away = $changes[$i]
    Animate "name$i" @((0, $below), ($in, $below), (($in + $roll), $here), ($away, $here), (($away + $roll), $above), ($loop, $above))
}
$press = @(, @(0, $here))
foreach ($t in $changes) { $press += @(($t - .1), $here), @($t, 'transform:translateY(2.5px)'), @(($t + .25), $here) }
Animate 'press' ($press + , @($loop, $here))

# ---- effects ----
$effects = 'BOOSTER', 'MOD', 'FX', 'DELAY', 'REVERB'
foreach ($i in 0..4) {
    $x = 326 + $i * 65
    $lights = $presets | ForEach-Object { $_.Lights[$i] }
    Draw "<circle cx=`"$x`" cy=`"51`" r=`"8`" fill=`"#0B0A0A`"/><circle cx=`"$x`" cy=`"51`" r=`"6.5`" fill=`"#2A2826`"/>"
    $changing = @($lights | Select-Object -Unique).Count -gt 1
    if ($changing -or $lights[0]) {
        $class = if ($changing) { " class=`"led$i`"" }
        Draw "<g$class opacity=`"$($lights[0])`"><circle cx=`"$x`" cy=`"51`" r=`"21`" fill=`"url(#glow)`"/><circle cx=`"$x`" cy=`"51`" r=`"6.5`" fill=`"url(#lamp)`"/></g>"
        if ($changing) { Follow "led$i" ($lights | ForEach-Object { "opacity:$_" }) (.15 + $i * .06) .18 }
    }
    Draw (Text $effects[$i] 19 $x 91 $ivory)
}

# ---- channels ----
$x = 652
foreach ($channel in @('CH1', 44), @('CH2', 44), @('PANEL', 56)) {
    $middle = $x + $channel[1] / 2
    Draw "<rect x=`"$x`" y=`"40`" width=`"$($channel[1])`" height=`"23`" rx=`"2.5`" fill=`"$ivory`"/>$(Text $channel[0] 18 $middle 58 $dark)"
    Draw "<rect x=`"$($middle - 15)`" y=`"77`" width=`"30`" height=`"14`" rx=`"7`" fill=`"#0B0A0A`"/><rect x=`"$($middle - 13.5)`" y=`"78`" width=`"27`" height=`"11`" rx=`"5.5`" fill=`"#2A2826`"/>"
    $x += $channel[1] + 6
}

# ---- knobs ----
$knobs = 'GAIN', 'VOLUME', 'BASS', 'MIDDLE', 'TREBLE', 'PRESENCE'
foreach ($i in 0..5) {
    $x = Num (96 + $i * 129.6)
    $turns = $presets | ForEach-Object { $_.Knobs[$i] * 3 - 150 }     # 0 is at seven o'clock, 100 at five
    Draw (Text $knobs[$i] 23 $x 150 $ivory)
    Draw "<g transform=`"translate($x 210)`"><circle cy=`"5`" r=`"54`" fill=`"url(#shade)`"/><path d=`"M-24.5 42.4L-28.5 49.4M24.5 42.4L28.5 49.4`" stroke=`"$ivory`" stroke-width=`"2.5`"/>"
    Draw "<g class=`"knob$i`" transform=`"rotate($($turns[0]))`"><use href=`"#cap`"/></g><circle r=`"31.5`" fill=`"url(#light)`"/><path class=`"knob$i`" transform=`"rotate($($turns[0]))`" d=`"M0-20V-36`" stroke=`"$ivory`" stroke-width=`"4.5`"/></g>"
    Follow "knob$i" ($turns | ForEach-Object { "transform:rotate(${_}deg)" }) (.12 + $i * .05) .9
}

$words = 'The front panel of the amp. The preset changes from Clean to Blues to Metal and the knobs turn to match.'
$file = @"
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 840 292" role="img" aria-label="$words">
<style>
$css@media (prefers-reduced-motion:reduce){*{animation:none!important}}
</style>
$svg</svg>
"@
[IO.File]::WriteAllText($Out, $file.Replace("`r`n", "`n"))
"$Out, $([math]::Round((Get-Item $Out).Length / 1KB)) KB"
