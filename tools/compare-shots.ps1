# Compares a freshly rendered frame with a preserved reference frame.
#
#   powershell -ExecutionPolicy Bypass -File tools\compare-shots.ps1 `
#       -ReferencePath build32\reference\bank-camera.png -CurrentPath build32\bankshot.png
#
# Prints how many pixels differ and where, so "the shore disappeared" becomes a number and a bounding box
# instead of an impression.  The frames in build32\reference were taken from the state committed as
# "the river's shore is the layer that cuts the water": if a change makes the shoreline vanish, the diff
# jumps from a few pixels to tens of thousands.
param(
    [Parameter(Mandatory = $true)][string] $ReferencePath,
    [Parameter(Mandatory = $true)][string] $CurrentPath,
    [int] $Tolerance = 8
)

Add-Type -AssemblyName System.Drawing

$referenceImage = [System.Drawing.Bitmap]::FromFile((Resolve-Path -LiteralPath $ReferencePath).Path)
$currentImage = [System.Drawing.Bitmap]::FromFile((Resolve-Path -LiteralPath $CurrentPath).Path)

try {
    if ($referenceImage.Width -ne $currentImage.Width -or $referenceImage.Height -ne $currentImage.Height) {
        Write-Output ("the frames have different sizes: {0}x{1} vs {2}x{3}" -f $referenceImage.Width,
                      $referenceImage.Height, $currentImage.Width, $currentImage.Height)
        exit 2
    }

    $width = $referenceImage.Width
    $height = $referenceImage.Height
    $differing = 0
    $minX = $width
    $maxX = -1
    $minY = $height
    $maxY = -1
    for ($y = 0; $y -lt $height; $y++) {
        for ($x = 0; $x -lt $width; $x++) {
            $a = $referenceImage.GetPixel($x, $y)
            $b = $currentImage.GetPixel($x, $y)
            if ([Math]::Abs($a.R - $b.R) -le $Tolerance -and
                [Math]::Abs($a.G - $b.G) -le $Tolerance -and
                [Math]::Abs($a.B - $b.B) -le $Tolerance) { continue }
            $differing++
            if ($x -lt $minX) { $minX = $x }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }

    $total = $width * $height
    $percent = 100.0 * $differing / $total
    Write-Output ("{0} of {1} pixels differ ({2:N2}%)" -f $differing, $total, $percent)
    if ($differing -gt 0) {
        Write-Output ("the differences lie in x {0}..{1}, y {2}..{3}" -f $minX, $maxX, $minY, $maxY)
    }
    if ($percent -gt 1.0) { exit 1 } else { exit 0 }
}
finally {
    $referenceImage.Dispose()
    $currentImage.Dispose()
}
