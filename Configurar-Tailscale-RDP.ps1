#Requires -Version 5.1
<#
.SYNOPSIS
    Prepara o PC de casa ou o PC cliente para usar a Ligação RDP pelo Tailscale.
.PARAMETER Modo
    Casa no PC que recebe ligações. Cliente no PC de onde vai ligar.
.PARAMETER Protocolo
    RustDesk para controlar a sessão atual. Rdp para usar o Ambiente de Trabalho Remoto do Windows.
    Com -Modo explícito, Rdp é o valor por defeito.
.PARAMETER IpCasa
    IPv4 Tailscale do PC de casa. Sem este argumento, o modo Cliente apresenta os PCs da rede.
.PARAMETER IpCliente
    Limita a nova regra de firewall do modo Casa ao IPv4 Tailscale do PC cliente.
.PARAMETER Porta
    Porta de ligação. Para Casa RDP, o script lê a porta configurada no Windows.
.PARAMETER ManterSuspensao
    Conserva o tempo de suspensão ao ligar à corrente no modo Casa.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('Casa', 'Cliente')]
    [string]$Modo,
    [ValidateSet('Rdp', 'RustDesk')]
    [string]$Protocolo = 'Rdp',
    [string]$IpCasa,
    [string]$IpCliente,
    [ValidateRange(1, 65535)]
    [int]$Porta = 3389,
    [switch]$ManterSuspensao
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

function Testar-IpTailscale {
    param([string]$Endereco)
    $ip = $null
    if (-not [Net.IPAddress]::TryParse($Endereco, [ref]$ip) -or
        $ip.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or
        $ip.ToString() -ne $Endereco) {
        return $false
    }
    $bytes = $ip.GetAddressBytes()
    return ($bytes[0] -eq 100 -and $bytes[1] -ge 64 -and $bytes[1] -le 127)
}

function Obter-Programa {
    param([string]$CaminhoRelativo)
    $roots = @($env:ProgramW6432, $env:ProgramFiles, ${env:ProgramFiles(x86)}) |
        Where-Object { $_ } | Select-Object -Unique
    foreach ($root in $roots) {
        $path = Join-Path $root $CaminhoRelativo
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            return $path
        }
    }
}

function Instalar-Tailscale {
    $cli = Obter-Programa 'Tailscale\tailscale.exe'
    if ($cli) {
        return $cli
    }
    $winget = Get-Command winget.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $winget) {
        throw 'O WinGet não está disponível. Instale o Tailscale em https://tailscale.com/download/windows e repita o script.'
    }

    Write-Host 'A instalar o Tailscale através do WinGet…'
    & $winget.Source install --exact --id Tailscale.Tailscale --source winget --no-upgrade | Out-Host
    $code = $LASTEXITCODE
    $cli = Obter-Programa 'Tailscale\tailscale.exe'
    if (-not $cli) {
        throw ('O Tailscale não foi encontrado após a instalação (WinGet {0}). Conclua a instalação e repita o script.' -f $code)
    }
    return $cli
}

function Instalar-RustDesk {
    $installed = Obter-Programa 'RustDesk\RustDesk.exe'
    if ($installed) {
        return $installed
    }

    $architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
    switch ($architecture) {
        'X64' {
            $asset = 'rustdesk-1.5.4-x86_64.msi'
            $hash = 'ED73B724F3E35ADADF5C8EC424A03FEE88729B37B7553379719A50F2B99C65FD'
        }
        'Arm64' {
            $asset = 'rustdesk-1.5.4-aarch64.msi'
            $hash = '284A34CD94820FE75474612745D25032BCC1CE056EDC0EF4D8E626A17052D77C'
        }
        default { throw 'O instalador RustDesk preparado neste pacote suporta Windows x64 e ARM64.' }
    }
    $msi = Join-Path ([IO.Path]::GetTempPath()) ('rustdesk-' + [Guid]::NewGuid().ToString('N') + '.msi')
    try {
        Write-Host 'A descarregar e verificar o instalador oficial do RustDesk…'
        Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/rustdesk/rustdesk/releases/download/1.5.4/$asset" -OutFile $msi
        $signature = Get-AuthenticodeSignature -LiteralPath $msi
        if ((Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash -ne $hash -or $signature.Status -ne 'Valid') {
            throw 'O instalador do RustDesk não passou a verificação de integridade e assinatura.'
        }
        $installer = Join-Path ([Environment]::SystemDirectory) 'msiexec.exe'
        $process = Start-Process -FilePath $installer -Verb RunAs -Wait -PassThru -ArgumentList @(
            '/i', ('"{0}"' -f $msi), '/passive', '/norestart', 'INSTALLPRINTER=N'
        )
        if ($process.ExitCode -notin @(0, 3010)) {
            throw ('Não foi possível instalar o RustDesk. Código do instalador {0}.' -f $process.ExitCode)
        }
        $installed = Obter-Programa 'RustDesk\RustDesk.exe'
        if (-not $installed) {
            throw 'Conclua a instalação do RustDesk e volte a executar este modo.'
        }
        return $installed
    } finally {
        if (Test-Path -LiteralPath $msi) {
            Remove-Item -LiteralPath $msi -ErrorAction Continue
        }
    }
}

function Obter-EstadoTailscale {
    param([string]$Cli)

    # Tailscale pode devolver JSON e um código de erro enquanto aguarda autenticação.
    $ErrorActionPreference = 'Continue'
    $raw = & $Cli status --json 2>$null
    if ($raw) {
        return ($raw -join [Environment]::NewLine) | ConvertFrom-Json -ErrorAction Stop
    }
}

function Ligar-Tailscale {
    param([string]$Cli)
    $state = Obter-EstadoTailscale $Cli
    if ($state -and $state.BackendState -eq 'Running') {
        return $state
    }

    Write-Host 'Se o Tailscale apresentar uma ligação de autenticação, abra-a e entre com a mesma conta nos dois PCs.'
    & $Cli up --timeout=10m | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw 'O Tailscale não conseguiu ligar. Confirme a ligação pela aplicação do Tailscale e repita o script.'
    }
    $state = Obter-EstadoTailscale $Cli
    if (-not $state -or $state.BackendState -ne 'Running') {
        throw 'O Tailscale ainda não está ligado. Conclua a autenticação e tente novamente.'
    }
    return $state
}

function Escolher-IpCasa {
    param($Estado, [string]$Endereco)
    $knownPeers = $Estado.PSObject.Properties['Peer']
    if (-not $knownPeers -or -not $knownPeers.Value) {
        throw 'Só foi encontrado este PC. Configure primeiro o PC de casa e use a mesma conta Tailscale nos dois.'
    }
    $peers = @(
        foreach ($entry in $knownPeers.Value.PSObject.Properties) {
            $peer = $entry.Value
            foreach ($ip in $peer.TailscaleIPs) {
                if (Testar-IpTailscale $ip) {
                    [pscustomobject]@{ Nome = $peer.HostName; Endereco = $ip }
                }
            }
        }
    )
    $peers = @($peers | Sort-Object Nome, Endereco)
    if ($peers.Count -eq 0) {
        throw 'Não foi encontrado outro PC com endereço IPv4 nesta rede Tailscale.'
    }
    if ($Endereco) {
        if ($peers.Endereco -notcontains $Endereco) {
            throw 'O IP indicado não pertence a um PC visível nesta rede Tailscale.'
        }
        return $Endereco
    }
    Write-Host 'Escolha o PC de casa.'
    for ($i = 0; $i -lt $peers.Count; $i++) {
        Write-Host ('  {0}. {1} ({2})' -f ($i + 1), $peers[$i].Nome, $peers[$i].Endereco)
    }
    $number = 0
    if (-not [int]::TryParse((Read-Host 'Número do PC'), [ref]$number) -or $number -lt 1 -or $number -gt $peers.Count) {
        throw 'Seleção inválida. Execute de novo e escolha o número do PC de casa.'
    }
    return $peers[$number - 1].Endereco
}

function Obter-InterfaceTailscale {
    param([string]$Endereco)
    for ($attempt = 0; $attempt -lt 10; $attempt++) {
        $interface = @(Get-NetIPAddress -IPAddress $Endereco -AddressFamily IPv4 -ErrorAction SilentlyContinue)
        if ($interface.Count -gt 0) { break }
        Start-Sleep -Milliseconds 500
    }
    if ($interface.Count -ne 1) {
        throw 'Não foi possível identificar uma única interface local para o endereço Tailscale.'
    }
    return $interface[0]
}

function Obter-OrigemPermitida {
    param($Regra, [string]$Origem)
    if ($Origem) { return $Origem }
    if ($Regra) {
        $previous = @((Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $Regra).RemoteAddress)
        if ($previous.Count -eq 1 -and (Testar-IpTailscale $previous[0])) {
            return $previous[0]
        }
    }
    return '100.64.0.0/10'
}

function Ativar-RdpTailscale {
    param([string]$Endereco, [string]$Origem, [int]$PortaRdp)
    $interface = Obter-InterfaceTailscale $Endereco
    $rdp = Get-CimInstance -Namespace 'root/CIMV2/TerminalServices' -ClassName Win32_TerminalServiceSetting
    $listener = Get-CimInstance -Namespace 'root/CIMV2/TerminalServices' -ClassName Win32_TSGeneralSetting -Filter "TerminalName='RDP-Tcp'"
    if (-not $rdp -or -not $listener) {
        throw 'O Windows não disponibiliza o serviço RDP. Confirme a edição e as políticas do PC.'
    }

    if ($listener.UserAuthenticationRequired -ne 1) {
        $nla = Invoke-CimMethod -InputObject $listener -MethodName SetUserAuthenticationRequired -Arguments @{
            UserAuthenticationRequired = [uint32]1
        }
        if ($nla.ReturnValue -ne 0) {
            throw ('Não foi possível exigir NLA. Código do Windows {0}.' -f $nla.ReturnValue)
        }
    }

    $ruleName = 'LigacaoRDP-Tailscale-In-TCP'
    $rule = Get-NetFirewallRule -Name $ruleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    $Origem = Obter-OrigemPermitida $rule $Origem
    $scope = @{
        Name                = $ruleName
        PolicyStore         = 'PersistentStore'
        Direction           = 'Inbound'
        Action              = 'Allow'
        Enabled             = 'True'
        Profile             = 'Any'
        EdgeTraversalPolicy = 'Block'
        InterfaceAlias      = [System.Management.Automation.WildcardPattern]::Escape($interface.InterfaceAlias)
        LocalAddress        = $Endereco
        RemoteAddress       = $Origem
        Protocol            = 'TCP'
        LocalPort           = $PortaRdp
        Service             = 'TermService'
    }
    $created = $false
    try {
        if ($rule) {
            Set-NetFirewallRule @scope | Out-Null
        } else {
            New-NetFirewallRule @scope -DisplayName 'Ligação RDP pela rede Tailscale' | Out-Null
            $created = $true
        }

        if ($rdp.AllowTSConnections -ne 1) {
            $allow = Invoke-CimMethod -InputObject $rdp -MethodName SetAllowTSConnections -Arguments @{
                AllowTSConnections      = [uint32]1
                ModifyFirewallException = [uint32]0
            }
            if ($allow.ReturnValue -ne 0) {
                throw ('Não foi possível ativar o RDP. Código do Windows {0}.' -f $allow.ReturnValue)
            }
        }
    } catch {
        if ($created) {
            Remove-NetFirewallRule -Name $ruleName -PolicyStore PersistentStore -Confirm:$false -ErrorAction Continue
        }
        throw
    }
}

function Definir-OpcaoRustDesk {
    param([string]$Executavel, [string]$Nome, [string]$Valor)
    & $Executavel --option $Nome $Valor | Out-Null
    $actual = (& $Executavel --option $Nome | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $actual -cne $Valor) {
        throw ("O RustDesk não confirmou a opção {0}. Confirme que o serviço está a correr e que a aplicação está atualizada." -f $Nome)
    }
}

function Ativar-RustDeskTailscale {
    param([string]$Executavel, [string]$Endereco, [string]$Origem, [int]$PortaRustDesk)

    $interface = Obter-InterfaceTailscale $Endereco
    $adapter = Get-NetAdapter -InterfaceIndex $interface.InterfaceIndex -IncludeHidden
    if ($adapter.InterfaceDescription -notlike 'Tailscale Tunnel*') {
        throw 'O endereço local não está associado ao adaptador Tailscale.'
    }
    $service = Get-Service -Name RustDesk
    if ($service.Status -ne 'Running') {
        Start-Service -Name RustDesk
        $service.WaitForStatus('Running', [TimeSpan]::FromSeconds(10))
    }
    $ruleName = 'LigacaoRDP-RustDesk-Tailscale-In-TCP'
    $rule = Get-NetFirewallRule -Name $ruleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    $Origem = Obter-OrigemPermitida $rule $Origem
    # O listener dual stack do RustDesk pode apresentar uma ligação IPv4 como IPv6 mapeado.
    $mapped = if ($Origem -eq '100.64.0.0/10') { '::ffff:100.64.0.0/106' } else { "::ffff:${Origem}/128" }
    Definir-OpcaoRustDesk $Executavel 'whitelist' "$Origem,$mapped"
    Definir-OpcaoRustDesk $Executavel 'verification-method' 'use-permanent-password'
    Definir-OpcaoRustDesk $Executavel 'approve-mode' 'password'
    Definir-OpcaoRustDesk $Executavel 'allow-only-conn-window-open' 'N'
    Definir-OpcaoRustDesk $Executavel 'direct-access-port' ([string]$PortaRustDesk)

    # O MSI pode ter uma exceção para todo o programa. Limite as entradas ao adaptador VPN.
    Get-NetFirewallApplicationFilter -PolicyStore PersistentStore |
        Where-Object { $_.Program -and [Environment]::ExpandEnvironmentVariables($_.Program) -eq $Executavel } |
        Get-NetFirewallRule |
        Where-Object {
            $_.Direction -eq 'Inbound' -and $_.Action -eq 'Allow' -and $_.Enabled -eq 'True' -and $_.Name -ne $ruleName
        } |
        Disable-NetFirewallRule | Out-Null

    $scope = @{
        Name                = $ruleName
        PolicyStore         = 'PersistentStore'
        Direction           = 'Inbound'
        Action              = 'Allow'
        Enabled             = 'True'
        Profile             = 'Any'
        EdgeTraversalPolicy = 'Block'
        InterfaceAlias      = [System.Management.Automation.WildcardPattern]::Escape($interface.InterfaceAlias)
        LocalAddress        = $Endereco
        RemoteAddress       = $Origem
        Protocol            = 'TCP'
        LocalPort           = $PortaRustDesk
        Program             = $Executavel
    }
    if ($rule) {
        Set-NetFirewallRule @scope | Out-Null
    } else {
        New-NetFirewallRule @scope -DisplayName 'RustDesk pela rede Tailscale' | Out-Null
    }
    Definir-OpcaoRustDesk $Executavel 'direct-server' 'Y'
    for ($attempt = 0; $attempt -lt 12; $attempt++) {
        $listeners = Get-NetTCPConnection -LocalPort $PortaRustDesk -State Listen -ErrorAction SilentlyContinue
        foreach ($listener in $listeners) {
            $owner = Get-Process -Id $listener.OwningProcess -ErrorAction SilentlyContinue
            if ($owner -and $owner.Path -eq $Executavel) {
                return
            }
        }
        Start-Sleep -Milliseconds 500
    }
    throw ("O RustDesk não abriu a porta {0}. Confirme no RustDesk que o acesso direto por IP está ativo e que a porta está disponível." -f $PortaRustDesk)
}

if (-not $Modo) {
    $options = if ($PSBoundParameters.ContainsKey('Protocolo')) {
        @("Casa $Protocolo", "Cliente $Protocolo")
    } else {
        @('Casa RustDesk', 'Cliente RustDesk', 'Casa Rdp', 'Cliente Rdp')
    }
    Write-Host 'Casa é o PC que recebe a ligação. Cliente é o PC de onde vai ligar.'
    for ($i = 0; $i -lt $options.Count; $i++) {
        Write-Host ('  {0}. {1}' -f ($i + 1), $options[$i])
    }
    $choice = 0
    if (-not [int]::TryParse((Read-Host 'Opção'), [ref]$choice) -or $choice -lt 1 -or $choice -gt $options.Count) {
        throw 'Opção inválida. Execute de novo e escolha uma das opções apresentadas.'
    }
    $Modo, $Protocolo = $options[$choice - 1] -split ' '
}
if ($Protocolo -eq 'RustDesk' -and -not $PSBoundParameters.ContainsKey('Porta')) {
    $Porta = 21118
}
foreach ($address in @($IpCasa, $IpCliente)) {
    if ($address -and -not (Testar-IpTailscale $address)) {
        throw 'Indique um IPv4 Tailscale válido no intervalo 100.64.0.0 a 100.127.255.255.'
    }
}
if ($Modo -eq 'Casa' -and ($IpCasa -or ($Protocolo -eq 'Rdp' -and $PSBoundParameters.ContainsKey('Porta')))) {
    throw 'Use -IpCasa no modo Cliente. No modo Casa RDP, o script lê a porta configurada no Windows.'
}
if ($Modo -eq 'Cliente' -and ($IpCliente -or $ManterSuspensao)) {
    throw 'Use -IpCliente e -ManterSuspensao no modo Casa.'
}

$description = if ($Modo -eq 'Casa') {
    $action = if ($Protocolo -eq 'RustDesk') {
        'Ligar Tailscale, instalar RustDesk se necessário e preparar o acesso à sessão atual pela VPN'
    } else {
        'Ligar Tailscale, ativar o modo não assistido e preparar RDP com NLA e firewall restrita à VPN'
    }
    if (-not $ManterSuspensao) { $action += ', manter o PC acordado quando ligado à corrente' }
    $action
} else {
    "Ligar Tailscale, preparar $Protocolo, guardar o perfil do PC de casa e testar a ligação"
}
if (-not $PSCmdlet.ShouldProcess($env:COMPUTERNAME, $description)) {
    return
}

if ($Modo -eq 'Casa') {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Abra este script como administrador no PC de casa.'
    }
    if ($Protocolo -eq 'Rdp') {
        $edition = Get-ItemPropertyValue 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name EditionID
        if ($edition -like 'Core*') {
            throw 'O Windows Home não recebe sessões RDP. Execute o modo Casa RDP no PC com Windows Pro.'
        }
        $Porta = [int](Get-ItemPropertyValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp' -Name PortNumber)
        if ($Porta -lt 1 -or $Porta -gt 65535) {
            throw 'A porta RDP configurada neste PC é inválida.'
        }
    }
} else {
    $app = Join-Path $PSScriptRoot 'LigacaoRDP.exe'
    if (-not (Test-Path -LiteralPath $app -PathType Leaf)) {
        $build = Join-Path $PSScriptRoot 'Build.ps1'
        if (-not (Test-Path -LiteralPath $build -PathType Leaf)) {
            throw 'Obtenha todos os ficheiros do código-fonte, incluindo Build.ps1.'
        }
        Write-Host 'A compilar a aplicação nesta pasta…'
        & $build -OutputPath $app
    }
}

$tailscale = Instalar-Tailscale
$status = Ligar-Tailscale $tailscale
$rustdesk = if ($Protocolo -eq 'RustDesk') { Instalar-RustDesk }

if ($Modo -eq 'Casa') {
    $ip = $status.TailscaleIPs | Where-Object { Testar-IpTailscale $_ } | Select-Object -First 1
    if (-not $ip) {
        throw 'Este PC ainda não tem um IPv4 Tailscale.'
    }
    & $tailscale set --unattended=true | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw 'Não foi possível ativar o modo não assistido do Tailscale.'
    }

    if ($Protocolo -eq 'RustDesk') {
        Ativar-RustDeskTailscale $rustdesk $ip $IpCliente $Porta
    } else {
        Ativar-RdpTailscale $ip $IpCliente $Porta
    }

    if (-not $ManterSuspensao) {
        $power = Join-Path ([Environment]::SystemDirectory) 'powercfg.exe'
        & $power /change standby-timeout-ac 0 | Out-Host
        if ($LASTEXITCODE -ne 0) {
            Write-Warning 'A suspensão ligada à corrente tem de ser ajustada nas Definições do Windows.'
        }
    }

    Write-Host ('PC de casa preparado para {0}. IP Tailscale {1} e porta {2}.' -f $Protocolo, $ip, $Porta)
    if ($Protocolo -eq 'RustDesk') {
        Write-Host 'No RustDesk deste PC, abra Definições > Segurança e defina a palavra-passe permanente.'
        Write-Host 'No outro PC, selecione o modo Cliente RustDesk.'
        Start-Process -FilePath $rustdesk -WorkingDirectory (Split-Path -LiteralPath $rustdesk)
    } else {
        Write-Host 'No outro PC execute o modo Cliente RDP. Use uma conta Windows com acesso remoto.'
    }
} else {
    $ip = Escolher-IpCasa $status $IpCasa
    $argument = if ($Protocolo -eq 'RustDesk') { '--adicionar-rustdesk' } else { '--adicionar-tailscale' }
    $process = Start-Process -FilePath $app -ArgumentList @($argument, $ip, [string]$Porta) -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        throw 'O perfil não foi guardado. Use a versão deste ZIP, feche outras janelas da Ligação RDP e repita o modo Cliente.'
    }

    Write-Host ('Perfil guardado para {0} na porta {1}.' -f $ip, $Porta)
    if ($Protocolo -eq 'RustDesk') {
        $route = Find-NetRoute -RemoteIPAddress $ip -ErrorAction SilentlyContinue | Select-Object -First 1
        $adapter = if ($route) { Get-NetAdapter -InterfaceIndex $route.InterfaceIndex -IncludeHidden -ErrorAction SilentlyContinue }
        if (-not $adapter -or $adapter.InterfaceDescription -notlike 'Tailscale Tunnel*') {
            Write-Warning 'O perfil foi guardado. Ligue o Tailscale nos dois PCs antes de testar a porta RustDesk.'
            return
        }
    }
    if (Test-NetConnection -ComputerName $ip -Port $Porta -InformationLevel Quiet -WarningAction SilentlyContinue) {
        Write-Host 'A porta respondeu. Abra a Ligação RDP e selecione o perfil guardado.'
    } else {
        Write-Warning 'O perfil está guardado, mas a porta não respondeu. Confirme que o PC de casa está ligado e que foi escolhida a porta certa.'
    }
}
