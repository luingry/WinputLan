# Changelog

All notable changes to Winput LAN are documented here.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions follow [Semantic Versioning](https://semver.org/).

## [0.8.0] - 2026-12-28

**Atualize o Winput LAN nos dois PCs.** PCs já reconhecidos continuam se conectando durante a troca, mas um vínculo novo com código só funciona quando os dois estão nesta versão.

### Alterado

- O vínculo por código usa uma troca de chaves mais forte. O código continua com 6 caracteres e o PC controlado continua pedindo a sua confirmação. Se o outro PC tiver uma versão anterior, o app avisa que é preciso atualizá-lo.
- O modo administrador roda de uma pasta protegida, com configurações próprias também protegidas. Se a opção estava ligada, o Windows pede uma nova confirmação; até lá o app funciona sem ela.
- Se a identidade de um PC reconhecido mudar, o app mantém o vínculo salvo e avisa, em vez de apagá-lo. Vincular de novo é uma escolha sua.
- Quando chega um pedido de controle, nenhum botão fica selecionado: Enter ou Espaço não aceitam o pedido por engano.
- O app não aceita mais conexões vindas do próprio PC.

### Corrigido

- PCs reconhecidos se conectam mesmo quando alguém errou o código várias vezes, e uma conexão parada não impede mais as outras.
- Configurações, PCs reconhecidos e a identidade deste PC não se perdem mais quando o arquivo está ocupado ou foi danificado: o app espera, não substitui o que não conseguiu ler e guarda uma cópia de reserva. Com muitos PCs reconhecidos, a lista não some mais ao reabrir.
- A janela podia travar ao cancelar uma conexão no momento em que ela terminava.
- Um dado inválido recebido numa sessão não fecha mais o app.
- O app não deixa mais uma cópia da chave no perfil do Windows a cada abertura.
- No SwissTechKnife, um início demorado com permissão de administrador não faz mais o módulo abrir o app repetidamente.
- O motivo de uma falha no vínculo não é mais trocado por uma mensagem genérica.

## [0.7.1] - 2026-12-09

### Corrigido

- A regra do firewall agora libera só a porta TCP do Winput LAN, só para computadores da rede local, em qualquer tipo de rede. Antes ela valia só em redes privadas: numa rede que o Windows marca como pública, ele mostrava o próprio aviso e, ao permitir, abria todas as portas, TCP e UDP, para qualquer endereço.
- Ao atualizar, a página do módulo pede uma vez **Permitir conexões de rede**. Esse clique troca a regra antiga pela nova e apaga as regras amplas criadas pelo aviso do Windows. O instalador do app avulso faz a troca sozinho.

## [0.7.0] - 2026-11-06

### Adicionado

- Nova janela **Conexão pelas extremidades**, aberta pelo botão **Configurar** abaixo de **Trocar computador pelas extremidades da tela**. Ela mostra os monitores dos dois PCs, com uma cor para cada PC e ícone de notebook na tela interna.
- Arraste um PC para organizar: ele sempre gruda no outro e se alinha ao início, ao centro ou ao fim do monitor vizinho. Durante o arraste, um contorno mostra onde ele vai ficar.
- As bordas em contato ficam em destaque verde, inteiras, e um mouse animado mostra por onde a troca acontece. A animação segue a configuração de animações do Windows.
- A troca pelas extremidades agora funciona em qualquer monitor, não só no principal. Para usar outro monitor do PC controlado, ele também precisa estar na versão 0.7.0 ou mais nova; com uma versão anterior, vale o monitor principal dele.

### Alterado

- Os botões de extremidade da janela principal deram lugar ao resumo das bordas e ao botão **Configurar**. Quem já usava a troca mantém as extremidades atuais até salvar na nova janela.
- A opção **Conectar pela extremidade quando desconectado** foi para a nova janela.

## [0.6.0] - 2026-11-06

### Adicionado

- Nova opção **Conectar pela extremidade quando desconectado**, abaixo de **Trocar computador pelas extremidades da tela** e desligada por padrão. Com ela ligada, tocar a extremidade deste PC conecta à máquina reconhecida, como o atalho faz, e passa o controle assim que a conexão é aceita.
- Depois de desconectar pelo botão, tocar a extremidade não reconecta até você conectar de novo pelo atalho ou pelo app. Com a máquina indisponível, uma nova tentativa pela extremidade acontece no máximo a cada 5 segundos.

## [0.5.1] - 2026-10-30

### Corrigido

- Como módulo do SwissTechKnife, quando o antivírus bloqueia ou coloca o Winput LAN em quarentena (por exemplo, um falso positivo do Windows Defender), a página do módulo mostra o bloqueio e como restaurar o app, em vez de só ficar parada.
- O Winput LAN volta a abrir sozinho assim que o arquivo é restaurado da quarentena, sem reiniciar o SwissTechKnife.
- Se o antivírus remover só uma das duas cópias do app, o módulo inicia a cópia que restou.
- Desativar o módulo ou fechar o SwissTechKnife enquanto o Winput LAN encerrava não gera mais um erro interno.

## [0.5.0] - 2026-10-28

### Adicionado

- Como módulo do SwissTechKnife, o duplo clique no ícone do módulo na área de notificação abre a janela do Winput LAN, como o botão **Abrir Winput LAN** (requer SwissTechKnife 0.5.1 ou mais novo).

## [0.4.0] - 2026-10-19

### Adicionado

- O Winput LAN agora também pode ser instalado como módulo do SwissTechKnife. Nele, o app inicia junto com o SwissTechKnife, fica sem ícone na área de notificação e é atualizado pelo próprio SwissTechKnife.
- Na primeira vez como módulo, as configurações, as máquinas reconhecidas e a identidade deste PC são copiadas da instalação normal, então os outros PCs continuam reconhecendo este.
- Como módulo, **Permitir controlar apps de administrador** pede a confirmação do Windows uma única vez; depois o app já inicia com essa permissão, sem novos avisos ao ligar o PC.

### Alterado

- O Winput LAN instalado normalmente e o módulo do SwissTechKnife nunca rodam ao mesmo tempo: enquanto um estiver aberto, o outro aguarda.

### Corrigido

- Com **Iniciar com o Windows** e **Permitir controlar apps de administrador** ligados, o Winput LAN não fecha mais sozinho depois de 3 dias, roda com prioridade normal e também inicia quando o notebook está na bateria.

## [0.3.34] - 2026-10-08

### Adicionado

- Ao abrir pela primeira vez uma versão nova, o Winput LAN mostra as notas da versão automaticamente.

### Alterado

- O aviso de atualização disponível agora usa uma janela no mesmo estilo do app, mostrando a versão instalada e a nova, com os botões **Sim** e **Não**.

## [0.3.33] - 2026-10-08

### Fixed

- The mouse could still vanish after quick back-and-forth edge switches. While the other PC has control, the local cursor must stay pinned in place; if it is found anywhere else, all motion was silently dropped and the cursor stayed hidden. It is now pinned again within 250 ms (and the mouse hook reinstalled), whether or not the hook was still running.

### Added

- Diagnostics in the log: `Hooks cursor-repinned` / `Hooks mouse-reinstalled` with the offset found, and `Focus on` / `Focus off` on the controlled PC.

## [0.3.32] - 2026-10-08

### Fixed

- The mouse no longer disappears after switching to the controlled PC through the screen edge. Windows could silently drop the mouse hook while the cursor was moving during the switch, leaving the local cursor hidden while the mouse went nowhere. The hook is now reinstalled after every switch, and a watchdog reinstalls it whenever the pinned cursor moves without the hook seeing it.

### Changed

- Edge switching no longer waits 250 ms after each switch, so control can go back and forth right away. The cursor only has to leave the edge once before the next switch.

## [0.3.31] - 2026-10-08

### Added

- Clicking the version number opens a compact "Release notes" window with the installed version's changelog entry.

## [0.3.30] - 2026-10-07

### Fixed

- Shortcut keys (Ctrl/Shift/Alt and the terminal key) no longer stay pressed on the controlling PC after the first switch following startup or pairing. The shortcut that starts the connection switches control while it is still held, before the input hooks had seen those keys; their releases were sent to the controlled PC and blocked locally. Keys already held when the hooks start are now recorded, and a release whose press was never seen always stays local.
- Hiding the cursor no longer runs on the input hook thread. Relaunching the cursor guard after a slow startup could stall input for seconds, making Windows skip the hook so key releases never reached the controlled PC.

## [0.3.29] - 2026-10-07

### Changed

- Problem reports start empty on every opening and keep uncertain attempts only in memory while the window is open, without saving or recovering drafts. Description and reproduction steps are limited to 1,000 characters each, with visible counters and automatic close after success.
- Report notifications use a readable HTML template with the application logo embedded as a binary PNG and the full diagnostic JSON attached.

### Fixed

- Remove the sidebar and use the full dashboard width. Move problem reports and update checks to bug and refresh icons beside the version, and hide the Admin and local network status labels.
- Reject missing or malformed CAPTCHA tokens before consuming the shared verification budget, and limit verification attempts to 20 per IP per day while preserving confirmations of already accepted reports.

## [0.3.28] - 2026-10-06

### Added

- In-app problem report window, available from the dashboard and tray menu.
- Automatic filtered diagnostics, encrypted local draft and recovery of uncertain send attempts.
- Cloudflare report service with Turnstile, atomic acceptance quotas, duplicate protection and durable email notifications.

## [0.3.27] - 2026-10-05

### Fixed

- Opening Winput LAN again now restores the existing window instead of starting another application instance that competes for the listener port, hotkeys and input hooks. Windows startup retries remain in the notification area. The cursor recovery helper remains independent.
- Switching to administrator mode waits for the previous application process to exit before taking ownership. Normal and elevated launches share the same instance protection within the user's Windows session.

## [0.3.26] - 2026-10-04

### Changed

- Faster start at Windows sign-in: the installer now precompiles Winput LAN to native code (NGen), so the app no longer compiles itself while every other startup program competes for the CPU. Uninstalling removes the native images. If precompiling is unavailable, the app runs exactly as before.

## [0.3.25] - 2026-10-02

### Fixed

- Ctrl, Shift or Alt no longer stay stuck down on the controlling PC after taking control back with the shortcut. When the keys were released while the switch was still running, Windows applied the release before the replayed press that hands the modifiers back, leaving them pressed until they were pressed and released again. A replayed press that arrives after its key's release is now dropped.

## [0.3.24] - 2026-10-02

### Fixed

- Returning through the other PC's edge now puts the cursor at the matching spot of this PC's edge. Before, it went back to where control had left: while the mouse was moving, a move Windows had already computed from the old cursor position reached the input hook right after the switch and undid the placement. The same fix removes a jump of about 50 px into the other PC when entering through an edge.

### Changed

- On the controlled PC, "Trocar computador pelas extremidades da tela" is now hidden, instead of shown disabled, while the controlling PC has it on.

## [0.3.23] - 2026-10-02

### Changed

- "Trocar computador pelas extremidades da tela" is now decided only by the PC that controls. While a controller with the option on is connected, the controlled PC disables its own option (and treats it as off), with a note saying which PC defines the edges. It unlocks when the session ends or the controller turns the option off.
- Every switch through an edge is recorded in the input log with the position along the edge, on both PCs. This helps confirm that the cursor arrives at the matching spot in both directions.

## [0.3.22] - 2026-10-02

### Added

- New preference "Trocar computador pelas extremidades da tela". When it is on, you choose one edge of each PC's primary monitor (left, right, top or bottom; right on this PC and left on the other by default). Touching this PC's edge switches control to the other PC, and its cursor appears at the matching spot of its own edge; touching the other PC's edge switches back the same way. Only primary monitors trigger switches and receive the cursor. A switch does not happen while a mouse button is held (drags and selections), while an app confines the cursor (games), or within 250 ms of the last switch. The settings of the controlling PC apply.
- The keyboard shortcuts work as before and keep each PC's cursor where it was.

### Compatibility

- Edge switching adds two frames to the protocol. Update both PCs to 0.3.22 before turning it on: an older controlled PC closes the session when it receives them. With the option off, nothing changes on the wire.

## [0.3.21] - 2026-10-02

### Changed

- Input now leaves and arrives on dedicated high-priority threads instead of the .NET thread pool. On the controller, each event used to wait for a pool thread wake-up and an I/O completion at normal priority; on the controlled PC, the socket reader held a normal-priority pool thread while the injector ran at the highest priority. A busy PC (game, build) no longer adds jitter there, and a saturated thread pool no longer stalls input. The wire protocol is unchanged.

## [0.3.20] - 2026-09-28

### Changed

- Removed the Alt menu-bar guard from the modifier carry-over: switching control now injects no key other than the held Ctrl/Shift/Alt themselves. Releasing the switch chord was verified not to open application menus.

## [0.3.19] - 2026-09-28

### Fixed

- Switching control with Ctrl+Alt+Shift held no longer fires a screenshot (or other) shortcut on the controlling PC. The key tap that keeps a carried-over Alt from opening a menu bar formed a chord with the held modifiers; it is now skipped when Ctrl is held (Ctrl already prevents the menu) and uses the unassigned key 0xE8 instead of 0xFF.

## [0.3.18] - 2026-09-28

### Changed

- Ctrl, Shift and Alt still held when control switches now carry over to the PC that takes control, so a shortcut like Ctrl+Alt+Shift+2 can be followed at once by other keys without pressing the modifiers again. The chord's own key (the 2) and other held keys are not carried over.

## [0.3.17] - 2026-09-25

### Changed

- Pace continuous mouse motion on the controlling PC: samples are merged and sent at most every 4 ms (about a quarter of the packets from a 1000 Hz mouse), which smooths control over Wi-Fi. Motion after a pause, clicks, keys and the wheel are never delayed.

### Fixed

- The pointer on the controlled PC no longer gets "stuck" after pushing against a limit: the tracked cursor now keeps to the ClipCursor area and to the monitors (no gaps between screens of different sizes), and resyncs with the real cursor after 50 ms idle instead of 250 ms.

## [0.3.16] - 2026-09-25

### Fixed

- Keep dragging responsive on the controlled PC: received mouse motion now merges while the target is busy injecting, instead of replaying a growing backlog event by event. Clicks, keys and releases keep their order.

## [0.3.15] - 2026-09-24

### Fixed

- Bound TCP/TLS connection attempts to 10 seconds and close pending sockets on cancellation, disconnection, supersession or shutdown, allowing the listener to recover.
- Detect heartbeat timeout independently of blocked input writes and use a monotonic clock, so congestion cannot leave a dead session marked connected.
- Close an overloaded input session and release remote keys/buttons instead of silently discarding their release events.
- Bind queued inputs to their capture activation and serialize focus/release/input writes, preventing old commands from crossing rapid local/remote switches.
- Keep held-key auto-repeat on the PC that received the original press.
- Rate-limit relative mouse motion diagnostics to four events per second, including failed injection reports.
- Serialize receiver cleanup with input injection so disconnect releases follow any in-flight key/button press.

### Tests

- Add TLS cancellation/timeout/retry, blocked-write heartbeat, rapid focus switching, queue saturation and held-key repeat regressions.

## [0.3.13] - 2026-09-24

### Fixed

- Prepare and reuse the cursor recovery process when Winput LAN opens, so switching control no longer starts a GUI process that briefly triggers Windows' working-in-background pointer.

## [0.3.12] - 2026-09-24

### Changed

- Hide the controller PC's system cursor while input goes to the other PC, then reload the configured cursor scheme when control returns. A separate guard process also restores the cursors if the controller exits unexpectedly.

## [0.3.11] - 2026-09-24

### Changed

- While input goes to the other PC, the controller's mouse cursor stays where it was instead of jumping to the centre of the main screen. Only a cursor within 50 px of a monitor edge is nudged inward, so motion towards that edge still reaches the other PC.

## [0.3.10] - 2026-09-24

### Fixed

- While controlling another PC, the mouse wheel reaches it even when another wheel tool (e.g. SmoothMice) installed its hook after Winput LAN. The mouse hook is moved back to the front of the chain on every switch to the remote PC.

## [0.3.9] - 2026-09-23

### Changed

- The notification-area icon stays visible for as long as the app runs, including while the window is open or maximized.
- Minimize only minimizes the window to the taskbar; hiding to the notification area now happens only on close ("Continuar em segundo plano ao fechar").

## [0.3.8] - 2026-09-23

### Fixed

- Connecting through the switch shortcut now also moves input to the other PC as soon as the session is ready, instead of needing a second press.
- After a disconnect, the controlled PC keeps showing the known controller by name, as "Aguardando conexão · Máquina já reconhecida", instead of "Máquina vinculada · Código novo necessário".

## [0.3.7] - 2026-09-23

### Added

- Red "Desconectar" button (Lucide unlink icon) to the left of "Conectar outra máquina", shown only while a session or request is active. It closes the connection on either side and returns input to this PC. Trust is kept: reconnecting is still recognized and honours automatic acceptance.

## [0.3.6] - 2026-09-23

### Added

- Preference "Permitir automaticamente conexões conhecidas" (off by default): a recognized controller, with a valid trust key and unchanged certificate, starts its session without the approval prompt. Unknown machines still need the code and approval.

### Changed

- Default window height is 862 px so the dashboard fits without a scrollbar; on first display the window grows further if the content still overflows, up to the work area.

## [0.3.5] - 2026-09-23

### Changed

- Default window size reduced by 20% (1251 × 805).

### Fixed

- Hovering some options no longer shows an empty white tooltip; tooltips are removed.

## [0.3.4] - 2026-09-23

### Changed

- Icons switched to a single library (Lucide, ISC licence) drawn by a new `Icon` control.
- Tighter type scale and font weights; buttons are more compact (40 px primary/secondary).
- "Controlar outra máquina" renamed to "Conectar outra máquina", now with a link icon.
- Machine rows drop the mouse/keyboard icons and their divider; the shortcuts list drops its status badges.
- README trimmed to end-user guidance.

### Fixed

- Declining or missing the UAC prompt for "Permitir controlar apps de administrador" now explains why the option stayed off, and the title bar shows "Admin" when the app runs elevated.

## [0.3.3] - 2026-09-23

### Fixed

- Shift combined with navigation keys (Home, End, arrows, Page Up/Down, Insert, Delete) now selects text on the controlled PC. Extended keys were injected as their numeric-keypad twins, and with Num Lock on Windows released Shift around them.

### Changed

- Heartbeat every 3 seconds (was 5); a lost link is detected after 9 seconds without reply (was 15).

## [0.3.2] - 2026-09-23

### Changed

- The switch-shortcut hint appears only on the machine opposite to the one receiving input.

## [0.3.1] - 2026-09-23

### Security

- Third input safeguard: the controlled PC injects input only while the controller has announced control focus on it. The controller announces focus before the first input of every activation.

### Fixed

- Intermittent disconnects: frames sent concurrently (heartbeat, input, ACK) could reach the wire out of sequence order and be rejected by the receiver.
- Label colour of primary buttons (e.g. "Controlar outra máquina") now matches their icon.
- The dialog close (×) button has a full 44 px click target instead of a sliver next to the title.

### Changed

- "Esta máquina" card: "Renovar código" sits next to the code with a rotate icon; preferences are one aligned column with app-styled checkboxes and an update-frequency chip.
- No chevron on this PC's own row.

## [0.3.0] - 2026-09-23

### Added

- Recognized machines: after one code pairing, the controller reconnects with only an approval click on the other PC. The code is required again when the controlled PC renews its code, or when either machine's identity or certificate changes.
- "Iniciar com o Windows": starts minimized in the notification area (elevated logon task when admin mode is on, so no UAC prompt at sign-in).
- Machine list shows real machine names, a "Controladora" badge on the controlling PC, and moves the green "Ativa" state to whichever machine is receiving input, on both PCs.

### Changed

- Updates button uses the Windows "Sync" system icon.
- The approval prompt brings the window forward even when the app is in the notification area.

## [0.2.5] - 2026-09-23

### Fixed

- Missing notification-area (tray) and window icon in installed copies: the icon is now embedded in the executable.

## [0.2.4] - 2026-09-23

### Changed

- Access code shortened to 6 characters (shown as "ABC DEF"). Both PCs must run 0.2.4 or newer to pair.
- Code field is masked: one box per character, automatic uppercase, look-alike symbols ignored, caret follows typing and backspace, paste fills all boxes and Enter sends the request.

## [0.2.3] - 2026-09-23

### Added

- "Permitir controlar apps de administrador": runs Winput LAN elevated so Task Manager and other elevated windows accept remote input.
- Notification on the controlled PC when Windows blocks remote input (elevated window in focus or UAC prompt).

### Fixed

- Window freezing during control: the input log is recorded passively and only rendered when "Ver logs de input" is open.
- Input log list has a maximum height with its own scrolling.

## [0.2.2] - 2026-09-23

### Changed

- Installer wizard uses the Winput LAN icon and brand art, in Brazilian Portuguese.

## [0.2.1] - 2026-09-23

### Added

- Automatic update checks (daily, weekly or off), download progress, silent install and automatic relaunch.
- Mouse side buttons (back/forward) and horizontal scrolling on the controlled machine.

### Fixed

- Controller cursor no longer moves along with the remote one: it stays pinned while control is remote.
- Smooth remote pointer: relative motion, input hooks on a dedicated thread and sampled latency ACKs.
- Clicks land where the remote cursor is, including on scaled and multi-monitor displays.
- Returning control with the shortcut works and no modifier key stays stuck on either machine.

## [0.2.0] - 2026-09-21

### Added

- Start Menu shortcut and RSA-signed OTA manifests for unsigned public setup releases.
- Passive one-way access flow, background tray option, and input latency instrumentation.

### Fixed

- Pairing overlay close/cancel behavior and the Controlar outra máquina icon/text color.
- Remote mouse stuck in place: pointer movement is no longer suppressed on the controller.
- The app exits after launching a verified update so the setup can replace its files.

## [0.1.0] - 2026-09-21

### Added

- Local-first WPF .NET Framework 4.8 application with one active LAN target.
- Mutual TLS pairing with transcript SAS, bilateral confirmation, certificate
  pinning, and DPAPI-protected private identity/pin material.
- Versioned binary frames, bounded input queue, mouse-only coalescing,
  injected-event filtering, global hotkeys, heartbeat, and fail-safe release.
- Neutral graphite UI with functional green accent, metadata-only transaction
  log, explicit Private firewall rule, updater manifest validation, Inno Setup,
  CI/release scripts, and dependency-light tests.

### Limitations

- No discovery, subnet scan, clipboard, telemetry, cloud control, secure desktop
  automation, or physical two-PC release acceptance yet.
- Physical two-PC release acceptance is still pending.
