$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Shrinkvert'
$tools = Join-Path $env:LOCALAPPDATA 'Shrinkvert'

if (Test-Path "$target\Shrinkvert.exe") {
    $process = Start-Process "$target\Shrinkvert.exe" unregister -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw 'Could not remove the menu entries.' }
}
foreach ($folder in $target, $tools) {
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
}
Write-Host 'Shrinkvert was removed'
