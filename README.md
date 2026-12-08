# Ligação RDP

Aplicação portátil para configurar perfis e abrir ligações por RDP ou RustDesk pelo Tailscale. Usa o .NET Framework 4.8 incluído no Windows 11. Em Windows 10, confirme que o .NET Framework 4.8 está disponível.

## Obter o código

Clone o repositório ou descarregue **Code → Download ZIP** e extraia os ficheiros para uma pasta em cada PC. No primeiro arranque do modo **Cliente**, o script compila `LigacaoRDP.exe` nessa pasta. Também pode compilar manualmente com `Build.ps1`.

Use a sua própria conta Tailscale nos dois PCs. O modo **Cliente** permite escolher o PC remoto da sua rede. Os perfis são guardados no Windows de cada utilizador e as palavras-passe são pedidas pelo respetivo cliente quando liga.

## Controlar a sessão atual com RustDesk

1. No PC que quer controlar, execute **Configurar.cmd como administrador** e escolha **1 — Casa RustDesk**. O script reaproveita o Tailscale, instala o RustDesk se necessário e prepara a porta **21118**. No RustDesk, entre em **Definições → Segurança** e defina uma **palavra-passe permanente do RustDesk**.
2. No PC de onde vai ligar, feche **LigacaoRDP.exe** se estiver aberto. Abra **Configurar.cmd** e escolha **2 — Cliente RustDesk**. Selecione o PC remoto da sua rede. O script guarda o perfil e testa a porta TCP. O Windows pode pedir autorização para instalar o RustDesk.
3. Abra **LigacaoRDP.exe**, selecione **PC de casa · RustDesk** e carregue em **Ligar**. Quando o RustDesk pedir, introduza a palavra-passe permanente definida no passo 1.

Neste modo, o script restringe a lista de IPs do RustDesk à rede Tailscale, configura a autenticação pela palavra-passe permanente e desativa as outras regras de entrada locais que autorizem diretamente o executável RustDesk instalado. A regra nova fica limitada ao IP e ao adaptador Tailscale. Para restringir também a origem a um único dispositivo, pode usar `Configurar.cmd -Modo Casa -Protocolo RustDesk -IpCliente 100.x.x.x` com o IPv4 Tailscale real do PC cliente.

O RustDesk pode mostrar a sessão como «direta e sem encriptação». A aplicação inicia o RustDesk apenas quando a rota para esse IPv4 usa o adaptador Tailscale. A cifragem é feita pelo túnel Tailscale. Mantenha a porta 21118 fechada no router. Antes de sair de casa, teste uma sessão completa através do hotspot do telemóvel. [Guia RustDesk pelo Tailscale](https://tailscale.com/docs/solutions/access-remote-desktops-with-rustdesk) · [Autenticação RustDesk](https://rustdesk.com/docs/en/self-host/client-configuration/advanced-settings/)

## Configuração por RDP

Para configurar também o RDP nativo, use os modos **3 — Casa Rdp** e **4 — Cliente Rdp**. Este modo usa as credenciais de uma conta **Windows** autorizada no PC de casa.

O modo **Casa** ativa o RDP e exige NLA. A regra que cria só permite TCP destinado ao IP e à interface Tailscale do PC de casa. As restantes regras da firewall ficam como estavam. Pode limitar a regra criada ao IP de um cliente com `-IpCliente`. Mantenha a porta RDP fechada no router. O modo **Cliente** guarda o perfil e testa a porta TCP. Se a conta Windows não for administradora, confirme nas definições do PC de casa que pertence aos utilizadores autorizados de Ambiente de Trabalho Remoto. [Configuração RDP da Microsoft](https://learn.microsoft.com/en-us/windows-server/remote/remote-desktop-services/clients/remote-desktop-allow-access) · [Guia RDP do Tailscale](https://tailscale.com/docs/solutions/access-remote-desktops-using-windows-rdp)

O modo **Casa** deixa o PC acordado quando ligado à corrente. Use `-ManterSuspensao` para conservar a configuração de suspensão. Se o PC de casa usar outra porta, execute, no cliente, `Configurar.cmd -Modo Cliente -Porta 3390`, substituindo `3390` pela porta que o modo **Casa** mostrou.

Para verificar as ações sem instalar ou alterar nada, execute `Configurar.cmd -Modo Casa -Protocolo RustDesk -WhatIf` ou substitua `Casa` por `Cliente`. Use `-Protocolo Rdp` para simular a configuração do RDP. Se o Windows bloquear os scripts de um ZIP de confiança, abra as **Propriedades** do ZIP, selecione **Desbloquear** e extraia novamente. O iniciador usa `RemoteSigned` apenas no processo PowerShell que abre.

## Primeira ligação

1. No PC que vai receber a ligação, abra **Definições → Sistema → Ambiente de Trabalho Remoto**. O botão **Configurar PC remoto** abre esta página quando a aplicação corre nesse PC.
2. Ative **Ambiente de Trabalho Remoto** numa rede de confiança. Mantenha a **Autenticação ao Nível da Rede (NLA)** ativa e conceda acesso à conta autorizada. O PC tem de estar ligado e acessível pela rede.
3. No PC de onde vai ligar, abra **LigacaoRDP.exe**. Use **Novo** e introduza o nome do PC ou o IP e a porta. Na instalação normal, a porta é **3389**. Pode acrescentar o utilizador do PC remoto.
4. Se estiver na mesma rede, use o nome do PC ou o seu IP local. Se estiver fora de casa, use o endereço da VPN.
5. Selecione **Testar ligação** para verificar se consegue chegar à porta. Selecione **Ligar** para abrir a sessão, ou **Guardar perfil** para poder ligar depois com um duplo clique. O Windows pede as credenciais.

O PC remoto precisa de Windows Pro, Enterprise, Education ou Server. Windows Home pode iniciar ligações RDP. [Requisitos e configuração da Microsoft](https://learn.microsoft.com/en-us/windows-server/remote/remote-desktop-services/clients/remote-desktop-allow-access)

## Ligar pela internet

Use uma VPN privada entre os dois computadores. Mantenha a porta 3389 fechada no router. Para uso pessoal, pode ligar os dois computadores à mesma rede privada do Tailscale e usar o IP `100.x.x.x` do PC remoto no perfil. Se precisar de ligar após um reinício, configure o modo não assistido do Tailscale no PC remoto. O plano Personal é gratuito para uso não comercial e permite até seis utilizadores. [Guia RDP do Tailscale](https://tailscale.com/docs/solutions/access-remote-desktops-using-windows-rdp) · [Planos do Tailscale](https://tailscale.com/pricing)

## Identidade e partilha

- Os perfis novos exigem um certificado válido para o nome ou IP introduzido. Se o PC remoto usa um certificado autoassinado, pode escolher **Avisar se a validação falhar** nesse perfil. Antes de aceitar o aviso do Windows, confirme a impressão digital com a que aparece no PC remoto em `certlm.msc`, no certificado em **Ambiente de Trabalho Remoto → Certificados**. Em caso de dúvida, cancele a ligação. [Certificado RDP autoassinado](https://learn.microsoft.com/en-us/troubleshoot/windows-server/remote/internal-error-has-occurred-connecting-remote-machine)
- Área de transferência, unidades de disco, impressoras e microfone vêm desligados. Ative apenas os recursos de que precisa. O Windows pode pedir uma confirmação adicional para os partilhar. A app gera ficheiros `.rdp` sem assinatura e a política do Windows pode limitar a abertura ou as partilhas. [Avisos de segurança dos ficheiros RDP](https://learn.microsoft.com/en-us/windows-server/remote/remote-desktop-services/remotepc/understanding-security-warnings)
- Os perfis ficam em `%LOCALAPPDATA%\LigacaoRDP\perfis.xml`, com a versão anterior em `perfis.xml.bak`. Incluem o endereço e o utilizador. O cliente é iniciado em modo público e pede as credenciais. A aplicação não guarda palavras-passe. As opções de sessão ficam em ficheiros locais e a aplicação limpa os que tenham mais de sete dias quando inicia outra ligação. [Modo público do cliente Windows](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/mstsc)

## Compilar

Num Windows com .NET Framework 4.8, execute `Build.ps1` a partir do PowerShell. A compilação usa o compilador C# do Windows e produz `LigacaoRDP.exe` junto do script. O executável gerado não tem assinatura de código.
