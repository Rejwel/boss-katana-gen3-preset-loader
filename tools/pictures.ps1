# Redraws everything in docs/img and the icon from the real window. Needs ffmpeg for the recordings.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) "katana-pictures-$PID"

& "$root\build.ps1" -Tool "$PSScriptRoot\Pictures.cs" -Out $work

# each one in a folder of its own, because the program keeps its presets next to itself
$running = foreach ($what in 'icon', 'clicking', 'ai') {
    New-Item -ItemType Directory "$work\$what" | Out-Null
    Copy-Item "$work\pictures.exe" "$work\$what"
    Start-Process "$work\$what\pictures.exe" $what -NoNewWindow -PassThru
}
$running | Wait-Process

Copy-Item "$work\icon\app.ico" "$root\src\app.ico"
$filter = 'scale=1000:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=96:stats_mode=full[p];[b][p]paletteuse=dither=none:diff_mode=rectangle'
foreach ($film in 'clicking', 'ai') {
    ffmpeg -loglevel error -y -framerate 25 -i "$work\$film\%04d.png" -vf $filter "$root\docs\img\$film.gif"
    "{0}.gif, {1:N0} KB" -f $film, ((Get-Item "$root\docs\img\$film.gif").Length / 1KB)
}
Remove-Item $work -Recurse
