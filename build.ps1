$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:RUSTFLAGS = "--remap-path-prefix=$env:USERPROFILE=/user"
cargo build --release --locked
if ($LASTEXITCODE) { throw 'Falló la compilación de Rust.' }
$target = if ($env:CARGO_TARGET_DIR) { $env:CARGO_TARGET_DIR } else { Join-Path $PWD 'target' }
$dist = Join-Path $PWD 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$compiler = "$fx\csc.exe"
$app = 'RustWall'
$files = @('RustWall.exe','RustWallPlayer.exe','RustWall.ico','THIRD-PARTY.txt','LICENSE.txt')
Copy-Item "$target\release\RustWallPlayer.exe", 'RustWall.ico', 'THIRD-PARTY.txt' -Destination $dist -Force
& $compiler /nologo /target:winexe /optimize+ /platform:x64 "/out:$dist\RustWall.exe" /win32icon:RustWall.ico /resource:src\Panel.xaml,Panel.xaml "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\WPF\PresentationCore.dll" "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\System.Xaml.dll" src\Panel.cs
if ($LASTEXITCODE) { throw 'Falló el panel de RustWall.' }
Copy-Item LICENSE "$dist\LICENSE.txt" -Force
$payload = @($files | ForEach-Object { "/resource:$dist\$_,$_" })
& $compiler /nologo /platform:x64 /target:winexe /optimize+ "/win32icon:$app.ico" "/out:$dist\Instalar-$app.exe" "/define:$app" /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll @payload Installer.cs
if ($LASTEXITCODE) { throw 'Falló el instalador.' }

