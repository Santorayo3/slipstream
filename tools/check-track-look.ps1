# Renders the track's two check frames and compares them with the preserved reference, so a change that
# loses the river's shore is caught in one command instead of by eye.
#
#   powershell -ExecutionPolicy Bypass -File tools\check-track-look.ps1
#
# Needs a running Unity Editor with the project open.  Exit code 0 = the look matches the reference
# (within 1% of the pixels), 1 = it changed, 2 = the render could not be produced.
param(
    [string] $ProjectPath = "E:\Meine Programme\Unity\Projects\slipstream\Slipstream 5000",
    [string] $RepositoryRoot = "E:\Meine Programme\Unity\Projects\slipstream"
)

$ErrorActionPreference = "Stop"
$render = Join-Path $RepositoryRoot "tools\render-track-checks.cs"
$referenceFolder = Join-Path $RepositoryRoot "build32\reference"
$compare = Join-Path $RepositoryRoot "tools\compare-shots.ps1"
$output = Join-Path $RepositoryRoot "build32"

if (-not (Test-Path (Join-Path $referenceFolder "bank-camera.png"))) {
    Write-Output "no reference frames in $referenceFolder - nothing to compare against"
    exit 2
}

& unity command script eval --file $render --timeout 180 --project-path $ProjectPath | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Output "the render failed (is the Editor open and ready?)"
    exit 2
}

$result = 0
foreach ($pair in @(@{ reference = "bank-camera.png"; current = "bankshot.png" },
                    @{ reference = "topdown.png"; current = "topdown.png" })) {
    Write-Output ("--- " + $pair.reference)
    & powershell -ExecutionPolicy Bypass -File $compare `
        -ReferencePath (Join-Path $referenceFolder $pair.reference) `
        -CurrentPath (Join-Path $output $pair.current)
    if ($LASTEXITCODE -ne 0) { $result = 1 }
}
exit $result
