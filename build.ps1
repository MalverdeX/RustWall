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
& $compiler /nologo /target:winexe /optimize+ /platform:x64 "/out:$dist\RustWall.exe" /win32icon:RustWall.ico /resource:src\Panel.xaml,Panel.xaml "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\WPF\PresentationCore.dll" "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\System.Xaml.dll" /r:System.Web.Extensions.dll src\Panel.cs src\Media.cs src\Library.cs src\Eco.cs src\RustFrame.cs /r:System.Windows.Forms.dll
if ($LASTEXITCODE) { throw 'Falló el panel de RustWall.' }
Copy-Item LICENSE "$dist\LICENSE.txt" -Force
$version = ((Get-Content Cargo.toml | Where-Object { $_ -match '^version\s*=' } | Select-Object -First 1) -split '"')[1]
"[assembly:System.Reflection.AssemblyVersion(`"$version.0`")]" | Set-Content "$dist\Version.cs" -Encoding ascii
& $compiler /nologo /target:winexe /platform:x64 /optimize+ "/out:$dist\Actualizador.exe" "/win32icon:$app.ico" "/define:$app" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll "$dist\Version.cs" Updates.cs
if ($LASTEXITCODE) { throw 'Falló el actualizador.' }
$files += 'Actualizador.exe'
$payload = @($files | ForEach-Object { "/resource:$dist\$_,$_" })
& $compiler /nologo /platform:x64 /target:winexe /optimize+ "/win32icon:$app.ico" "/out:$dist\Instalar-$app.exe" "/define:$app" /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll @payload Installer.cs
if ($LASTEXITCODE) { throw 'Falló el instalador.' }
$hash = (Get-FileHash "$dist\Instalar-$app.exe" -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  Instalar-$app.exe" | Set-Content "$dist\SHA256SUMS.txt" -Encoding ascii
