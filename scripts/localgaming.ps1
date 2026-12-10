<#
.SYNOPSIS
    Prepares this PC as a LocalGaming server and starts it.

.DESCRIPTION
    Checks every requirement and, for anything missing, asks before installing it:
    FFmpeg, .NET 10 SDK and Node.js (winget), VIIPER (virtual controller driver, from its official
    GitHub release, signature checked), the build in .\dist and the firewall rule.
    Steps that need administrator rights open the Windows permission prompt for that step only.
    Then the server starts in this window, with its panel (addresses, QR code, Q to quit).

.PARAMETER Rebuild
    Rebuild the client and the server even if .\dist already exists (e.g. after a git pull).

.PARAMETER Yes
    Answer "yes" to every question (unattended setup).

.PARAMETER NoStart
    Prepare everything but do not start the server.
#>
param(
    [switch]$Rebuild,
    [switch]$Yes,
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is much faster without the progress bar
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$repo = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $repo 'dist'
$serverExe = Join-Path $dist 'LocalGaming.Server.exe'
$viiperExe = Join-Path $env:LOCALAPPDATA 'VIIPER\viiper.exe'
$firewallRuleName = 'LocalGaming Server'

# ---------- Output helpers ----------

function Write-Title([string]$text) {
    Write-Host ''
    Write-Host "  $text" -ForegroundColor Magenta
}
function Write-Ok([string]$text) { Write-Host "   [OK]   $text" -ForegroundColor Green }
function Write-Missing([string]$text) { Write-Host "   [FALTA] $text" -ForegroundColor Yellow }
function Write-Info([string]$text) { Write-Host "          $text" -ForegroundColor DarkGray }
function Write-Fail([string]$text) { Write-Host "   [ERRO] $text" -ForegroundColor Red }

function Confirm-Step([string]$question, [bool]$defaultYes = $true) {
    if ($Yes) { return $true }
    $hint = if ($defaultYes) { '[S/n]' } else { '[s/N]' }
    $answer = Read-Host "          $question $hint"
    if ([string]::IsNullOrWhiteSpace($answer)) { return $defaultYes }
    return $answer.Trim().ToLowerInvariant().StartsWith('s') -or $answer.Trim().ToLowerInvariant().StartsWith('y')
}

# After a winget install, this window still has the old PATH: reload it from the registry.
function Update-SessionPath {
    $machine = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $user = [Environment]::GetEnvironmentVariable('Path', 'User')
    $env:Path = "$machine;$user"
}

function Install-WithWinget([string]$id, [string]$label) {
    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
        Write-Fail "winget não encontrado. Instale '$label' manualmente e rode o script de novo."
        return $false
    }
    Write-Info "Instalando $label (winget $id)..."
    winget install --id $id --exact --silent --accept-package-agreements --accept-source-agreements | Out-Host
    Update-SessionPath
    return $true
}

# Runs one command as administrator (Windows shows its permission prompt) and waits.
function Invoke-Elevated([string]$command) {
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    $process = Start-Process powershell -Verb RunAs -Wait -PassThru -WindowStyle Hidden `
        -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded
    return $process.ExitCode -eq 0
}

function Test-Tool([string]$name) { [bool](Get-Command $name -ErrorAction SilentlyContinue) }

Write-Host ''
Write-Host '  ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━' -ForegroundColor Magenta
Write-Host '   LocalGaming · preparar e iniciar o servidor' -ForegroundColor White
Write-Host '  ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━' -ForegroundColor Magenta

# ---------- 1. Windows ----------

Write-Title '1. Windows'
$build = [Environment]::OSVersion.Version.Build
if ($build -ge 19041) { Write-Ok "Windows build $build" }
else { Write-Fail "Windows build ${build}: a captura de tela precisa do Windows 10 2004 (19041) ou mais novo."; exit 1 }

$gpu = Get-CimInstance Win32_VideoController | Where-Object { $_.Name -notmatch 'Basic|Remote|Virtual' } | Select-Object -First 1
if ($gpu) { Write-Ok "GPU: $($gpu.Name)" } else { Write-Missing 'GPU dedicada não encontrada (o vídeo vai usar a CPU, mais lento)' }

# ---------- 2. Tools ----------

Write-Title '2. Ferramentas'

if (Test-Tool ffmpeg) { Write-Ok 'FFmpeg' }
else {
    Write-Missing 'FFmpeg (captura e codificação de vídeo)'
    if (Confirm-Step 'Instalar o FFmpeg agora?') { [void](Install-WithWinget 'Gyan.FFmpeg' 'FFmpeg') }
    if (-not (Test-Tool ffmpeg)) { Write-Fail 'Sem FFmpeg não há vídeo. Instale e rode de novo.'; exit 1 }
    Write-Ok 'FFmpeg instalado'
}

$needsBuild = $Rebuild -or -not (Test-Path $serverExe)

if ($needsBuild) {
    $sdks = if (Test-Tool dotnet) { (& dotnet --list-sdks) -join "`n" } else { '' }
    if ($sdks -match '(?m)^10\.') { Write-Ok '.NET 10 SDK' }
    else {
        Write-Missing '.NET 10 SDK (para compilar o servidor)'
        if (Confirm-Step 'Instalar o .NET 10 SDK agora?') { [void](Install-WithWinget 'Microsoft.DotNet.SDK.10' '.NET 10 SDK') }
        if (-not ((& dotnet --list-sdks) -join "`n" -match '(?m)^10\.')) { Write-Fail 'Sem o .NET 10 SDK não dá para compilar.'; exit 1 }
        Write-Ok '.NET 10 SDK instalado'
    }

    $nodeMajor = if (Test-Tool node) { [int]((& node --version).TrimStart('v').Split('.')[0]) } else { 0 }
    if ($nodeMajor -ge 20) { Write-Ok "Node.js $nodeMajor" }
    else {
        Write-Missing 'Node.js 20+ (para compilar a página do navegador)'
        if (Confirm-Step 'Instalar o Node.js LTS agora?') { [void](Install-WithWinget 'OpenJS.NodeJS.LTS' 'Node.js LTS') }
        if (-not (Test-Tool node)) { Write-Fail 'Sem Node.js não dá para compilar a página.'; exit 1 }
        Write-Ok 'Node.js instalado'
    }
}
else {
    Write-Ok 'Já compilado em .\dist (use -Rebuild para recompilar)'
}

# ---------- 3. Controller (VIIPER) ----------

Write-Title '3. Controle virtual (VIIPER)'
$driver = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -match 'USBip|usbip' }

if ((Test-Path $viiperExe) -and $driver) {
    Write-Ok 'VIIPER e driver usbip-win2'
}
else {
    Write-Missing 'VIIPER (sem ele, vídeo e som funcionam, mas os controles não)'
    Write-Info 'Ele cria um controle de Xbox 360 virtual. Instala o driver usbip-win2 (assinado) e pede para reiniciar.'
    if (Confirm-Step 'Baixar e instalar o VIIPER agora?') {
        try {
            $release = Invoke-RestMethod 'https://api.github.com/repos/Alia5/VIIPER/releases/latest' -Headers @{ 'User-Agent' = 'LocalGaming-setup' }
            $asset = $release.assets | Where-Object { $_.name -eq 'viiper-windows-amd64.exe' } | Select-Object -First 1
            if (-not $asset) { throw "a versão $($release.tag_name) não tem viiper-windows-amd64.exe" }

            $download = Join-Path ([IO.Path]::GetTempPath()) "localgaming-viiper-$($release.tag_name)"
            New-Item -ItemType Directory -Force $download | Out-Null
            $installer = Join-Path $download $asset.name
            Write-Info "Baixando VIIPER $($release.tag_name)..."
            Invoke-WebRequest $asset.browser_download_url -OutFile $installer

            $signature = Get-AuthenticodeSignature $installer
            if ($signature.Status -ne 'Valid') { throw "assinatura digital inválida ($($signature.Status)): instalação cancelada" }
            Write-Info "Assinatura OK: $($signature.SignerCertificate.Subject)"

            Write-Info 'Instalando (o Windows vai pedir permissão de administrador; recuse o Autostart)...'
            Start-Process $installer -ArgumentList 'install' -Verb RunAs -Wait
            if (Test-Path $viiperExe) {
                Write-Ok 'VIIPER instalado'
                Write-Host '          Reinicie o PC antes de usar o controle (o driver só carrega depois do reinício).' -ForegroundColor Yellow
            }
            else { Write-Fail "VIIPER não apareceu em $viiperExe. Veja a seção VIIPER do README." }
        }
        catch { Write-Fail "Não deu para instalar o VIIPER: $($_.Exception.Message)" }
    }
}

# ---------- 4. Build ----------

Write-Title '4. Compilação'
if ($needsBuild) {
    try {
        Push-Location (Join-Path $repo 'client')
        Write-Info 'Página do navegador (npm ci + build)...'
        npm ci --no-audit --no-fund --loglevel=error | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'npm ci falhou' }
        npm run build | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'build da página falhou' }
        Pop-Location

        # A running server locks its .exe: stop it before replacing.
        Get-Process LocalGaming.Server -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $serverExe } | Stop-Process -Force

        Write-Info 'Servidor (dotnet publish -> .\dist)...'
        dotnet publish (Join-Path $repo 'server\src\LocalGaming.Server') -c Release -o $dist --nologo -v quiet | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou' }
        Write-Ok "Compilado em $dist"
    }
    catch {
        Pop-Location -ErrorAction SilentlyContinue
        Write-Fail $_.Exception.Message
        exit 1
    }
}
else { Write-Ok "Usando $serverExe" }

# ---------- 5. Network ----------

Write-Title '5. Rede'
$publicProfiles = @(Get-NetConnectionProfile | Where-Object { $_.NetworkCategory -eq 'Public' })
if ($publicProfiles.Count -eq 0) { Write-Ok 'Rede marcada como Privada' }
else {
    foreach ($p in $publicProfiles) { Write-Missing "A rede '$($p.Name)' ($($p.InterfaceAlias)) está como Pública" }
    Write-Info 'Em rede Pública o Windows bloqueia os outros dispositivos. Só mude se for a rede da sua casa.'
    if (Confirm-Step 'Marcar como Privada? (pede administrador)' $false) {
        $aliases = ($publicProfiles | ForEach-Object { "'$($_.InterfaceAlias)'" }) -join ','
        if (Invoke-Elevated "Set-NetConnectionProfile -InterfaceAlias $aliases -NetworkCategory Private") { Write-Ok 'Rede agora é Privada' }
        else { Write-Fail 'Não foi possível mudar a rede.' }
    }
}

$rule = Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue | Where-Object { $_.Program -eq $serverExe } |
    ForEach-Object { $_ | Get-NetFirewallRule } | Where-Object { $_.Enabled -eq 'True' -and $_.Direction -eq 'Inbound' -and $_.Action -eq 'Allow' }
if ($rule) { Write-Ok 'Firewall libera o servidor (redes privadas)' }
else {
    Write-Missing 'Regra de firewall para o servidor'
    Write-Info 'O vídeo usa portas UDP variadas, então a regra é para o programa, só em redes privadas.'
    if (Confirm-Step 'Criar a regra agora? (pede administrador)') {
        $command = "New-NetFirewallRule -DisplayName '$firewallRuleName' -Direction Inbound -Action Allow -Profile Private -Program '$serverExe' | Out-Null"
        if (Invoke-Elevated $command) { Write-Ok 'Regra de firewall criada' }
        else { Write-Fail 'Não foi possível criar a regra: só este PC vai conseguir abrir.' }
    }
}

# ---------- 6. Start ----------

if ($NoStart) {
    Write-Host ''
    Write-Host '  Tudo pronto. Para iniciar: .\LocalGaming.cmd' -ForegroundColor Green
    exit 0
}

Write-Title '6. Iniciando'
Write-Info 'O painel do servidor aparece abaixo. [Q] encerra.'
Push-Location $dist
try { & $serverExe }
finally { Pop-Location }
