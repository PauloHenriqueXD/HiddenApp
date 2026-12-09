# Compila o wireproxy (https://github.com/whyvl/wireproxy, licença ISC) a partir do código oficial
# e coloca em Assets\wireproxy.exe, onde o HiddenApp.csproj embute no .exe (aba Rotas).
# Precisa do Git e do Go (https://go.dev/dl/). A versão fica em tools\wireproxy.version.
# Uso (na pasta do projeto):  powershell -ExecutionPolicy Bypass -File tools\build-wireproxy.ps1

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content (Join-Path $PSScriptRoot 'wireproxy.version') -Raw).Trim()
$src = Join-Path ([IO.Path]::GetTempPath()) "wireproxy-src-$version"

if (-not (Test-Path $src)) {
    git clone --quiet --depth 1 --branch $version https://github.com/whyvl/wireproxy.git $src
}
Push-Location $src
try {
    $env:GOOS = 'windows'; $env:GOARCH = 'amd64'; $env:CGO_ENABLED = '0'
    go build -trimpath -ldflags "-s -w" -o (Join-Path $root 'Assets\wireproxy.exe') ./cmd/wireproxy
    if ($LASTEXITCODE -ne 0) { throw "go build falhou" }
}
finally { Pop-Location }
Copy-Item (Join-Path $src 'LICENSE') (Join-Path $root 'Assets\wireproxy-LICENSE.txt') -Force
Write-Host "wireproxy $version -> Assets\wireproxy.exe"
