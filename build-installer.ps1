# Сборка установщика Lumyrix (один файл со встроенным .NET — на другом ПК ничего доустанавливать не нужно)
#   powershell -ExecutionPolicy Bypass -File E:\Claude\Lumyrix\build-installer.ps1
# Результат: installer\Output\Lumyrix-Setup-<версия>.exe и .zip рядом.
# Установщик — это сама программа: запущенная под именем «...Setup...», она показывает мастер установки.

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$proj = Join-Path $root 'src\Lumyrix\Lumyrix.csproj'
$publish = Join-Path $root 'src\Lumyrix\obj\setup-publish'
$out = Join-Path $root 'installer\Output'

[xml]$csproj = Get-Content $proj
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish $proj -c Release -r win-x64 --self-contained true -o $publish `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:GenerateDocumentationFile=false -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки' }

New-Item -ItemType Directory -Force $out | Out-Null
$binary = Get-Item (Join-Path $publish 'Lumyrix.exe')
if ($binary.VersionInfo.ProductVersion -ne $version) { throw "Неверная версия EXE" }
$setup = Join-Path $out "Lumyrix-Setup-$version.exe"
Copy-Item (Join-Path $publish 'Lumyrix.exe') $setup -Force

$zip = Join-Path $out "Lumyrix-Setup-$version.zip"
Compress-Archive -Path $setup -DestinationPath $zip -CompressionLevel Optimal -Force

$size = [math]::Round((Get-Item $setup).Length / 1MB, 1)
$zipSize = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Установщик: $setup ($size МБ)" -ForegroundColor Green
Write-Host "Архив для отправки: $zip ($zipSize МБ)" -ForegroundColor Green
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    if ($archive.Entries.Count -ne 1 -or $archive.Entries[0].FullName -ne (Split-Path $setup -Leaf)) { throw "Неверный состав ZIP" }
    $stream = $archive.Entries[0].Open()
    try {
        if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash $setup).Hash) { throw "EXE в ZIP отличается" }
    } finally { $stream.Dispose() }
} finally { $archive.Dispose() }
