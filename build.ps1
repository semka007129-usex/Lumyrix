# Сборка Lumyrix в папку App\ (главный файл запуска: App\Lumyrix.exe)
#   powershell -ExecutionPolicy Bypass -File E:\Claude\Lumyrix\build.ps1            — сборка
#   powershell -ExecutionPolicy Bypass -File E:\Claude\Lumyrix\build.ps1 -Shortcut  — сборка + ярлык на рабочем столе
#   powershell -ExecutionPolicy Bypass -File E:\Claude\Lumyrix\build.ps1 -SelfContained — со встроенным .NET (для ПК без .NET 10)
param([switch]$Shortcut, [switch]$SelfContained)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'App'
$proj = Join-Path $root 'src\Lumyrix\Lumyrix.csproj'

$publish = Join-Path $root 'src\Lumyrix\obj\app-publish'
New-Item -ItemType Directory -Force $out | Out-Null

$sc = if ($SelfContained) { 'true' } else { 'false' }
dotnet publish $proj -c Release -r win-x64 --self-contained $sc -o $publish `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки' }

Copy-Item (Join-Path $publish 'Lumyrix.exe') (Join-Path $out 'Lumyrix.exe.new') -Force
$target = Join-Path $out 'Lumyrix.exe'
if (Test-Path $target) {
    [System.IO.File]::Replace("$target.new", $target, "$target.bak")
} else { [System.IO.File]::Move("$target.new", $target) }
Copy-Item (Join-Path $root 'LICENSE.txt') $out

$exe = Join-Path $out 'Lumyrix.exe'
$shell = New-Object -ComObject WScript.Shell
function New-Link($path) {
    $l = $shell.CreateShortcut($path)
    $l.TargetPath = $exe
    $l.WorkingDirectory = $out
    $l.IconLocation = "$exe,0"
    $l.Description = 'Lumyrix — яркость и цветопередача экрана'
    $l.Save()
}
New-Link (Join-Path $root 'Lumyrix.lnk')
if ($Shortcut) { New-Link (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Lumyrix.lnk') }

Write-Host "Готово: $exe" -ForegroundColor Green
