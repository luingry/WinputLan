<p align="center">
  <img src="docs/images/logo.png" alt="Winput LAN logo" width="112" height="112" />
</p>

<h1 align="center">Winput LAN</h1>

<p align="center">
  <strong>One mouse and keyboard for all your PCs.</strong><br />
  Push the pointer past the edge of the screen and carry on at the other computer, over your own network.
</p>

<p align="center">
  <a href="https://github.com/luingry/WinputLan/releases/latest"><img src="https://img.shields.io/github/v/release/luingry/WinputLan?style=flat-square&label=release&color=6C9EF8" alt="Latest release" /></a>
  <img src="https://img.shields.io/badge/SwissTechKnife-module-E8743C?style=flat-square" alt="Also a SwissTechKnife module" />
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows&logoColor=white" alt="Windows 10 | 11" />
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=flat-square" alt=".NET Framework 4.8" />
  <img src="https://img.shields.io/badge/language-Portugu%C3%AAs-555?style=flat-square" alt="Interface in Portuguese" />
</p>

<p align="center">
  <a href="https://github.com/luingry/WinputLan/releases/latest"><b>⬇ Download for Windows</b></a>
  &nbsp;·&nbsp;
  <a href="#how-it-works">How it works</a>
  &nbsp;·&nbsp;
  <a href="#swisstechknife-module">SwissTechKnife module</a>
  &nbsp;·&nbsp;
  <a href="#for-developers">For developers</a>
  &nbsp;·&nbsp;
  <a href="README.pt-BR.md">Leia em português</a>
</p>

<p align="center">
  <img src="docs/images/edge-layout.png" alt="The edge connection window: the main PC's monitors next to the laptop's screen, with the crossing edge highlighted in green" width="820" />
</p>

## Why

A PC and a laptop on the same desk usually mean two mice, two keyboards and a hand going back and forth all day.

With Winput LAN, the mouse and keyboard of one PC control the others. You switch with a shortcut, or just by pushing the pointer off the screen.

- **Through the edge of the screen.** Arrange the monitors the way they sit on your desk, and the pointer crosses from one PC to the other.
- **Or with a shortcut.** One key combination for each computer.
- **Pair once.** After the first connection, the PCs recognize each other.
- **You authorize it.** The controlled PC has to accept the request, unless you let known machines in.
- **Only on your network.** The connection is encrypted and goes straight from one PC to the other, with no account and no cloud.

## Getting started

The interface is in Portuguese, so the names below are the ones you see on the screen.

1. Download `WinputLan-<version>-setup.exe` from the [latest release](https://github.com/luingry/WinputLan/releases/latest) and install it **on both PCs**. The installer asks for administrator rights to allow the app through the firewall, for your local network only.
2. Open **Winput LAN** on both.
3. On the PC you want to control, find the IP address and the code it shows.
4. On the other PC, click **Conectar outra máquina** (connect another machine) and enter the IP address and the code.
5. Accept the request on the controlled PC.

From then on, just click the machine or use the shortcut, and accept on the other PC.

The installer has no digital signature, so Windows may show a warning: choose **More info** → **Run anyway**.

## How it works

| You want to… | Do this |
|---|---|
| Switch between the PCs | **Ctrl + Shift + Alt + 1** and **Ctrl + Shift + Alt + 2** |
| Change those shortcuts | **Editar atalhos** |
| Cross through the edge of the screen | Check **Trocar computador pelas extremidades da tela**, click **Configurar** and drag the monitors until they match your desk |
| Connect just by touching the edge | In the same window, check **Conectar pela extremidade quando desconectado** |
| Stop having to accept every time | On the controlled PC, check **Permitir automaticamente conexões conhecidas** |
| Control windows such as Task Manager | On the controlled PC, check **Permitir controlar apps de administrador** and confirm the Windows prompt with that PC's own mouse and keyboard |
| Have it always ready | Check **Iniciar com o Windows (minimizado)** and **Continuar em segundo plano ao fechar** |

The app looks for updates on its own (daily, weekly or never, as you prefer) and updates itself.

## SwissTechKnife module

Winput LAN is also a module of [SwissTechKnife](https://github.com/luingry/SwissTechKnife), the app that brings small Windows tools together. Open SwissTechKnife → **Modules** → **Winput LAN** → **Install**.

The first time, the module copies your settings and the PCs you already paired from the installed app. If its page shows **Permitir conexões de rede** (allow network connections), click it once to open the firewall. SwissTechKnife then starts and updates Winput LAN for you.

The app and the module never run together: while the app is open, the module waits.

## Privacy

Mouse and keyboard control happens inside your local network, over an encrypted connection, with no account and no cloud service.

The app goes online to look for updates. Apart from that, only **Reportar problema** (report a problem) sends anything, and only when you click **Enviar relato**:

- **What is sent:** your description and a technical diagnosis with versions, monitors, operating preferences and recent events. The form does not show this diagnosis.
- **What is not sent:** what you type, the names of the PCs, network addresses and pairing secrets.
- **Where it goes:** the project's Cloudflare infrastructure, for up to 90 days.
- Closing the window discards the text; there is no draft.

## Good to know

- Windows permission screens (UAC) only accept the PC's own physical mouse and keyboard.
- To use other monitors of the controlled PC when crossing through the edge, both PCs need version 0.7.0 or newer.
- The clipboard is not shared: copying on one PC and pasting on the other does not work.
- The report form uses the Microsoft Edge WebView2 Runtime, which most PCs already have. If it is missing, the window tells you.

## Requirements

Windows 10 or 11 on both PCs, on the same local network. .NET Framework 4.8 is already part of Windows.

## For developers

```powershell
# Besides the .NET SDK, needs the C++ (x64) tools of Visual Studio Build Tools for the native launcher
pwsh -File scripts/build.ps1 -Configuration Release   # build + tests
powershell -File scripts/pack-module.ps1              # SwissTechKnife module package
```

- [Architecture](docs/ARCHITECTURE.md), [protocol](docs/PROTOCOL.md), [security](docs/SECURITY.md) and [testing](docs/TESTING.md)
- [How to publish a version](docs/RELEASING.md)
- [Module: hosted mode, administrator and firewall](docs/SWISSTECHKNIFE.md)
- [Report service](docs/BUG_REPORTS_SETUP.md)
