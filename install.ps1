$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Shrinkvert'

dotnet publish "$PSScriptRoot\src\Shrinkvert.App" -c Release --self-contained -o $target --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Build failed. Close Shrinkvert if it is running, then try again.' }

$process = Start-Process "$target\Shrinkvert.exe" register -Wait -PassThru
if ($process.ExitCode -ne 0) { throw 'Could not add the menu entries.' }
Write-Host "Installed in $target"
