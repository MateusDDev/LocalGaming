# Checks whether this Windows is ready to run the LocalGaming server.
# Read-only: it installs and changes nothing. Run from the repository root:
#   powershell -ExecutionPolicy Bypass -File scripts\check-server-pc.ps1

$ErrorActionPreference = 'SilentlyContinue'
$repo = Split-Path -Parent $PSScriptRoot
$results = @()

function Add-Result([string]$item, [bool]$ok, [string]$detail, [string]$fix = '') {
    $script:results += [pscustomobject]@{ Item = $item; Status = $(if ($ok) { 'OK' } else { 'FALTA' }); Detail = $detail; Fix = $fix }
}

function Find-Exe([string]$name, [string[]]$extraPaths) {
    $cmd = Get-Command $name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($pattern in $extraPaths) {
        $hit = Get-ChildItem -Path $pattern -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    return $null
}

# 1. Windows version (process loopback audio and ddagrab need Windows 10 2004+)
$build = [Environment]::OSVersion.Version.Build
Add-Result 'Windows 10 2004+ / 11' ($build -ge 19041) "build $build"

# 2. GPU and driver
$gpus = Get-CimInstance Win32_VideoController | ForEach-Object { "$($_.Name) (driver $($_.DriverVersion))" }
Add-Result 'GPU' ($gpus.Count -gt 0) ($gpus -join '; ')

# 3. FFmpeg with a hardware H.264 encoder and Desktop Duplication capture
$ffmpeg = Find-Exe 'ffmpeg' @("$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Gyan.FFmpeg*\*\bin\ffmpeg.exe")
if ($ffmpeg) {
    $encoders = (& $ffmpeg -hide_banner -encoders 2>$null) -join "`n"
    $filters = (& $ffmpeg -hide_banner -filters 2>$null) -join "`n"
    # Being compiled into FFmpeg is not enough: encode one test frame to prove the GPU has it.
    $hw = @('h264_amf', 'h264_nvenc', 'h264_qsv') | Where-Object {
        $encoders -match $_ -and $(& $ffmpeg -hide_banner -loglevel error -f lavfi -i color=black:s=256x256:d=0.1 -frames:v 1 -c:v $_ -f null - 2>$null; $LASTEXITCODE -eq 0)
    }
    Add-Result 'FFmpeg' $true $ffmpeg
    Add-Result 'Encoder H.264 de hardware' ($hw.Count -gt 0) ($(if ($hw) { $hw -join ', ' } else { 'nenhum (só CPU: libx264)' }))
    Add-Result 'Captura ddagrab' ($filters -match 'ddagrab') ''
    if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) {
        Add-Result 'FFmpeg no PATH' $false 'instalado, mas fora do PATH deste terminal' 'abra um terminal novo ou configure Capture:Ffmpeg:ExecutablePath'
    }
}
else {
    Add-Result 'FFmpeg' $false 'não encontrado' 'winget install Gyan.FFmpeg'
}

# 4. Build tools (only needed to build here; a published folder does not need them)
$dotnetSdks = (& dotnet --list-sdks 2>$null) -join '; '
Add-Result '.NET 10 SDK (só para compilar aqui)' ($dotnetSdks -match '^10\.|; 10\.') ($(if ($dotnetSdks) { $dotnetSdks } else { 'não instalado' })) 'winget install Microsoft.DotNet.SDK.10'
$node = (& node -v 2>$null)
Add-Result 'Node 20+ (só para compilar o cliente)' ($node -match '^v(2[0-9]|[3-9][0-9])') ($(if ($node) { $node } else { 'não instalado' })) 'winget install OpenJS.NodeJS.LTS'

# 5. Project files and builds
Add-Result 'Código do projeto' (Test-Path "$repo\server\LocalGaming.slnx") $repo
Add-Result 'Cliente web compilado (wwwroot)' (Test-Path "$repo\server\src\LocalGaming.Server\wwwroot\index.html") '' 'cd client; npm ci; npm run build'

# 6. VIIPER (virtual controller) and its usbip-win2 driver
$viiper = Find-Exe 'viiper' @("$env:LOCALAPPDATA\VIIPER\viiper.exe")
Add-Result 'VIIPER' ([bool]$viiper) ($(if ($viiper) { $viiper } else { 'não encontrado' })) 'rode .\LocalGaming.cmd (instala o VIIPER)'
$usbip = Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -match 'usbip' -or $_.InstanceId -match 'usbip' }
$usbipText = ($usbip | ForEach-Object { "$($_.FriendlyName) [$($_.Status)]" }) -join '; '
Add-Result 'Driver usbip-win2' ([bool]$usbip) ($(if ($usbip) { $usbipText } else { 'não encontrado' })) 'rode .\LocalGaming.cmd e reinicie o PC'

# 7. Network: the LAN must be "Private" and the server must be allowed through the firewall
$profiles = Get-NetConnectionProfile | ForEach-Object { "$($_.InterfaceAlias)=$($_.NetworkCategory)" }
Add-Result 'Rede privada' (@(Get-NetConnectionProfile | Where-Object NetworkCategory -eq 'Private').Count -gt 0) ($profiles -join '; ') 'Configurações > Rede > Propriedades > Rede privada'
# The rule must point at the exact exe: a rule for an old build folder silently does nothing.
$serverExe = "$repo\dist\LocalGaming.Server.exe"   # where scripts\localgaming.ps1 publishes it
$rules = Get-NetFirewallApplicationFilter | Where-Object { $_.Program -eq $serverExe } |
    ForEach-Object { $_ | Get-NetFirewallRule } | Where-Object { $_.Enabled -eq 'True' -and $_.Direction -eq 'Inbound' -and $_.Action -eq 'Allow' }
Add-Result 'Firewall libera LocalGaming.Server.exe' ([bool]$rules) ($(if ($rules) { ($rules.Profile | Select-Object -Unique) -join ', ' } else { "sem regra para $serverExe" })) 'rode .\LocalGaming.cmd (cria a regra)'

$results | Format-Table -AutoSize -Wrap
$missing = @($results | Where-Object Status -eq 'FALTA')
if ($missing.Count -eq 0) { Write-Host 'Tudo pronto.' -ForegroundColor Green }
else { Write-Host "$($missing.Count) item(ns) faltando: veja a coluna Fix." -ForegroundColor Yellow }
