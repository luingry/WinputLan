<p align="center">
  <img src="docs/images/logo.png" alt="Logo do Winput LAN" width="112" height="112" />
</p>

<h1 align="center">Winput LAN</h1>

<p align="center">
  <strong>Um mouse e um teclado para todos os seus PCs.</strong><br />
  Leve o cursor até a borda da tela e continue no outro computador, pela sua própria rede.
</p>

<p align="center">
  <a href="https://github.com/luingry/WinputLan/releases/latest"><img src="https://img.shields.io/github/v/release/luingry/WinputLan?style=flat-square&label=release&color=6C9EF8" alt="Última versão" /></a>
  <img src="https://img.shields.io/badge/SwissTechKnife-m%C3%B3dulo-E8743C?style=flat-square" alt="Também é um módulo do SwissTechKnife" />
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows&logoColor=white" alt="Windows 10 | 11" />
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=flat-square" alt=".NET Framework 4.8" />
  <img src="https://img.shields.io/badge/idioma-Portugu%C3%AAs-555?style=flat-square" alt="Português" />
</p>

<p align="center">
  <a href="https://github.com/luingry/WinputLan/releases/latest"><b>⬇ Baixar para Windows</b></a>
  &nbsp;·&nbsp;
  <a href="#como-usar">Como usar</a>
  &nbsp;·&nbsp;
  <a href="#módulo-do-swisstechknife">Módulo do SwissTechKnife</a>
  &nbsp;·&nbsp;
  <a href="#para-desenvolvedores">Para desenvolvedores</a>
  &nbsp;·&nbsp;
  <a href="README.md">Read in English</a>
</p>

<p align="center">
  <img src="docs/images/edge-layout.png" alt="Janela Conexão pelas extremidades: os monitores do PC principal ao lado da tela do notebook, com a borda de passagem destacada em verde" width="820" />
</p>

## Por quê

Um PC e um notebook na mesma mesa costumam significar dois mouses, dois teclados e a mão indo de um lado para o outro o dia todo.

Com o Winput LAN, o mouse e o teclado de um PC controlam os outros. Você passa de um para o outro com um atalho ou só empurrando o cursor para fora da tela.

- **Pela borda da tela.** Organize os monitores como eles estão na sua mesa e o cursor atravessa de um PC para o outro.
- **Ou por atalho.** Uma combinação de teclas para cada computador.
- **Pareie uma vez.** Depois da primeira conexão, os PCs se reconhecem.
- **Você autoriza.** O PC controlado precisa aceitar o pedido, a menos que você libere as máquinas conhecidas.
- **Só na sua rede.** A conexão é criptografada e vai direto de um PC ao outro, sem conta e sem nuvem.

## Começando

1. Baixe `WinputLan-<versão>-setup.exe` na [última versão](https://github.com/luingry/WinputLan/releases/latest) e instale **nos dois PCs**. O instalador pede permissão de administrador para liberar o app no firewall, somente para a sua rede local.
2. Abra o **Winput LAN** nos dois.
3. No PC que será controlado, veja o IP e o código exibidos.
4. No outro PC, clique em **Conectar outra máquina** e informe o IP e o código.
5. Aceite o pedido no PC controlado.

Nas próximas vezes, basta clicar na máquina ou usar o atalho e aceitar no outro PC.

O instalador não tem assinatura digital, então o Windows pode mostrar um aviso: clique em **Mais informações** → **Executar assim mesmo**.

## Como usar

| Você quer… | Faça assim |
|---|---|
| Alternar entre os PCs | **Ctrl + Shift + Alt + 1** e **Ctrl + Shift + Alt + 2** |
| Trocar esses atalhos | **Editar atalhos** |
| Passar pela borda da tela | Marque **Trocar computador pelas extremidades da tela**, clique em **Configurar** e arraste os monitores até ficarem como na sua mesa |
| Conectar só de encostar na borda | Na mesma janela, marque **Conectar pela extremidade quando desconectado** |
| Não precisar aceitar toda vez | No PC controlado, marque **Permitir automaticamente conexões conhecidas** |
| Controlar janelas como o Gerenciador de Tarefas | No PC controlado, marque **Permitir controlar apps de administrador** e confirme o aviso do Windows com o mouse e o teclado dele |
| Deixar sempre pronto | Marque **Iniciar com o Windows (minimizado)** e **Continuar em segundo plano ao fechar** |

O app procura atualizações sozinho (todo dia, toda semana ou nunca, como você preferir) e se atualiza.

## Módulo do SwissTechKnife

O Winput LAN também é um módulo do [SwissTechKnife](https://github.com/luingry/SwissTechKnife), o app que reúne pequenas ferramentas para Windows. Abra o SwissTechKnife → **Módulos** → **Winput LAN** → **Instalar**.

Na primeira vez, o módulo copia suas configurações e os PCs já pareados do app instalado. Se a página do módulo mostrar **Permitir conexões de rede**, clique uma vez para liberar o firewall. O SwissTechKnife passa a iniciar e atualizar o Winput LAN por você.

O app e o módulo nunca rodam juntos: enquanto o app estiver aberto, o módulo espera.

## Privacidade

O controle do mouse e do teclado acontece dentro da sua rede local, com conexão criptografada, sem conta e sem serviço na nuvem.

O app acessa a internet para procurar atualizações. Fora isso, só **Reportar problema** envia algo, e apenas quando você clica em **Enviar relato**:

- **O que vai:** a sua descrição e um diagnóstico técnico com versões, monitores, preferências de funcionamento e eventos recentes. O formulário não mostra esse diagnóstico.
- **O que não vai:** o que você digita, os nomes dos PCs, os endereços de rede e os segredos de pareamento.
- **Para onde:** a infraestrutura Cloudflare do projeto, por até 90 dias.
- Fechar a janela descarta o texto; não há rascunho.

## Bom saber

- As telas de permissão do Windows (UAC) só aceitam o mouse e o teclado físicos do próprio PC.
- Para usar outros monitores do PC controlado na passagem pela borda, os dois PCs precisam da versão 0.7.0 ou mais nova.
- A área de transferência não é compartilhada: copiar em um PC e colar no outro não funciona.
- O formulário de relato usa o Microsoft Edge WebView2 Runtime, que já vem na maioria dos PCs. Se faltar, a janela avisa.

## Requisitos

Windows 10 ou 11 nos dois PCs, na mesma rede local. O .NET Framework 4.8 já faz parte do Windows.

## Para desenvolvedores

```powershell
# Além do .NET SDK, precisa das ferramentas de C++ (x64) do Visual Studio Build Tools para o iniciador nativo
pwsh -File scripts/build.ps1 -Configuration Release   # build + testes
powershell -File scripts/pack-module.ps1              # pacote do módulo do SwissTechKnife
```

- [Arquitetura](docs/ARCHITECTURE.md), [protocolo](docs/PROTOCOL.md), [segurança](docs/SECURITY.md) e [testes](docs/TESTING.md)
- [Como publicar uma versão](docs/RELEASING.md)
- [Módulo: modo hospedado, administrador e firewall](docs/SWISSTECHKNIFE.md)
- [Serviço de relatos](docs/BUG_REPORTS_SETUP.md)
