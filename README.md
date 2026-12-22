# Ilha

The iPhone Dynamic Island on Windows: a black pill floating at the top of the main monitor that grows, shrinks and
changes shape to show what is going on. It runs all the time without weighing the PC down (almost no processor and
about 125 MB of memory with everything on) and only takes the keyboard when you click it.

**Version 1.0.0:** the interface speaks Portuguese and English, following the Windows language, with an option in
Settings. The documentation is in English. Version 0.4 brought the main menu with every tool, the "< Menu" button and
Esc, the border that shows up on dark backgrounds, the time on the pill, the color picker, the file shelf, quick
notes, the per-app mixer, the recording indicator, the Claude limit and the air conditioner that only speaks up when
it changes.

## How to use

- **Install:** `powershell -ExecutionPolicy Bypass -File .\ferramentas\instalar.ps1` (in a regular terminal). It goes
  to `%LOCALAPPDATA%\Programs\Ilha`, gets an "Ilha" shortcut in the Start menu and starts with Windows. Running it again
  updates it; `-Desinstalar` removes everything (the settings stay).
- Once it is open, the island icon shows up next to the clock.
- **Icon menu (right click):** pause the island, docked to the edge (notch style) or floating, start with Windows,
  demo, **Settings...** (the window with everything), open config.json, open the Ilha folder (logs and measurements),
  check for updates and quit. Left click on the icon opens and closes the island.
- **Language:** the interface follows the Windows display language (Portuguese when Windows is in Portuguese, English
  otherwise). To force one, open **Settings...** and pick **Language: Automatic / Português / English**, or set
  `language` in `config.json` to `"auto"`, `"pt"` or `"en"`. The change applies right away: the modules restart and
  the icon menu is rebuilt in the new language.
- **Demo:** in the menu, turns on and off a 1 minute timer, a song, Claude Code working, PC usage, GPT answering and
  the animation gallery (all fake), shows an alert, or "Tour all the states" runs a tour by itself. From the command line:
  `Ilha.exe --demo claude` (or `timer`, `midia`, `uso`, `ia`, `galeria`), with `--expandir` to open the card.
- **Global hotkey:** `Ctrl + Alt + Space` opens the island; press it again to close it. If another program already
  uses it, the island takes `Ctrl + Shift + Space` and says so in the icon balloon. With nothing going on, it opens the
  **main menu**.
- **Mouse:** hovering gives a preview (it grows a little); clicking expands it with the controls; moving the mouse
  away collapses it after 600 ms (`atrasoRecolherMs`), and so does clicking outside.
- **Menu and back:** every open card has "< Menu" at the top. After you click the island, Esc goes back to the menu
  and, on the menu, collapses it. The island only listens to the keyboard after a click on it (Esc is never captured
  in the rest of Windows).
- **Dragging files:** drop files on the island to keep them on the shelf. With the island hidden, hold the file near
  the top center of the screen and the pill shows up to receive it.

## What it does

- **With nothing to show**, it stays as a small empty pill, over any window.
- **It hides** only in competitive games and in video or other full screen content (the programs in
  `appsDeConteudo`: browsers, players, PowerPoint). A regular full screen game keeps the island. When a video hides it,
  touching the top edge of the screen with the mouse, near the middle, brings it back.
- **Something new shows up expanded** for a few seconds and then turns into the compact pill.
- **Two things at once:** the most important one on the pill, the other in a bubble next to it.
- **Alerts** (headphones connected, the timer finished, Claude or Codex finished) open the island for a few seconds.
- **Competitive mode:** with a game from the list in focus (CS2, Rocket League, Valorant...), nothing shows up except
  the timer and its alert. Detection is only by the name of the program in focus, without touching the game (safe for
  anti-cheat).
- **Windows Do Not Disturb:** while it is on, the island does not open by itself for alerts, only for the timer
  finishing.

## Modules

Each one is turned on and off in the settings window (or in `config.json` → `modulos` → id → `ligado`).

| Module | What it does | Hotkey |
|---|---|---|
| Media | what is playing, cover art, visualizer, controls, drag to seek, mouse wheel = volume | |
| Volume | level when it changes; in the card, switch the audio output and the mixer (volume and mute per app) | |
| Privacy | camera (green) or microphone (orange) in use: a ring around the time on the pill, or a dot when the time is not showing; a dot next to the time in the menu; the card says who is using them | |
| Brightness | the main monitor's brightness as a slider in the menu, over DDC/CI (no tile if the monitor does not answer) | |
| Timer | timer, stopwatch and pomodoro; type `25m`, `1h30`, `90s`; or ask Orla | `Ctrl + Alt + R` |
| PC usage | shows up when the processor, graphics card or memory is maxed out; card with everything | `Ctrl + Alt + U` |
| Claude Code | shows up only while working or asking for attention, in the app, the terminal or an editor, with nothing to set up; notice when done, when it asks a question or needs a permission (approve or deny it from the island with the hook below); in the card of a session of the Claude app, its model, effort and permission mode (Auto, Manual, Accept edits, Plan, Bypass permissions), switched in the app, and a field to send it a message | |
| Codex | the same for OpenAI's Codex, the app and the terminal: the project and the step on the pill, the other conversations at work in the card, and a notice when it finishes, stops with an error, asks a question or needs a permission (answered in Codex). It only reads the files Codex writes in `~/.codex`: nothing to set up | Codex from August 2026 or later |
| Color picker | magnifier, exact pixel color in hex, RGB and HSL, history | `Ctrl + Alt + P` |
| Shelf | files and folders kept on the island to drag out later (only the path, nothing is copied) | |
| Quick note | one line with date and time in the Obsidian inbox (`arquivo` in the config) | `Ctrl + Alt + N` |
| Recording | red dot and elapsed time when OBS is recording or an app captures the screen | |
| Recorder | records from the menu: "Record video" (the screen, the webcam, or the screen with the webcam in a rounded corner with a shadow) and "Record audio" (microphone and/or the PC's sound), with the PC's sound and the microphone as switches. Video goes to `Videos\Ilha` as MP4, encoded on the NVIDIA card; audio to `Music\Ilha` as WAV. The island stays out of the recording. While recording audio, the collapsed island shows a live waveform. "Recordings" (on both cards, or a click on the "Recording saved" notice) opens the island's own player window with the latest ones. Video needs ffmpeg (`winget install Gyan.FFmpeg`) and an NVIDIA card | `Ctrl + Alt + G` (video) |
| Claude limit | session and weekly usage and when it resets (from the Claude Code status line) | |
| Calculator | math, units and live exchange rates | `Ctrl + Alt + K` |
| Translator | translates the selected text in any program, or a text typed from the menu. Short texts go through Google; long ones go to GPT or Claude when there is a key in "AI keys", in the settings | `Ctrl + Alt + T` |
| Air | the air conditioner through the `ar-do-quarto` server, in the menu (power, temperature, mode, fan and the display light); tells you when the air changes | `Ctrl + Alt + A` |
| Fundo Vivo | "Wallpaper" in the menu: a picker like choosing a wallpaper on the iPhone or a face on the Apple Watch, with only the wallpapers you chose from [Fundo Vivo](https://github.com/FelipeWASD83/fundo-vivo)'s library in a row (the middle one big, the neighbours smaller at the sides). The wheel, the arrows or a click on a neighbour slides it; a click on the middle one, or Enter, puts it on the selected monitor. "Choose" lists the whole library to pick from. Needs Fundo Vivo | |
| Headphones | photo and battery of the headphones when they connect (and the card of the Logitech G213 and Razer Huntsman V3 HE TKL wired keyboards when they are plugged in), and a warning when the battery falls to 50%, 25%, 10%, 5% and 1% (AirPods: 50%, 20%, 10% and under 10%); the Logitech G502 X Plus mouse too, read from G HUB. A short animation when one of them starts charging | G HUB running for the mouse |
| Caps Lock | a short notice when Caps Lock turns on or off (for keyboards without the light) | |
| Game score | with a competitive game in front, the pill is the live score: game, score with the team marks and clock; the card has the mode, map, your numbers and the last five results. The games' own icons and team art (CS2's CT and T shields and Premier badge, BF6's NATO and PAX emblems) are read from the games installed on the PC. A skull slashed by two red cuts on a kill, "GOOOOOOOOOL!" lighting up letter by letter on a goal, "EZ" or "GG" at the end, each with its sound. Counter-Strike 2 (Game State Integration) and Rocket League (Stats API), both official and switched on by the island, and Battlefield 6 read off the screen (Conquest). "In game" in the settings: live score, hide or nothing | |
| Achievements | trophies for hours played: per game at 10, 50, 100, 250, 500 and 1000 hours, and for all games at 100 to 5000 hours (Steam's own count, and the island's clock for games outside Steam). "Achievements" in the menu shows the medals and the next goal of each game. They unlock while you play (the running Steam game's minutes count right away) | |
| Clips | while a competitive game is in front, the last seconds of the screen and the PC's sound stay recorded; the big moments (multi kills, ace, win, goal, epic save) become 30-second clips that the island offers to keep at the end of the match, and Ctrl+Alt+C cuts one any time. The Games card shows the last ones | ffmpeg (winget install Gyan.FFmpeg) and an NVIDIA card (NVENC) |
| Focus | modes like the iPhone's (Do Not Disturb, Work, Gaming, Sleep, and your own): on from the menu or by themselves on a schedule or while an app is open; each can silence the island, turn on Windows' Do Not Disturb, filter alerts, change the wallpaper (Fundo Vivo), the volume and the brightness, and puts it all back when it turns off. A Do Not Disturb ball in the menu too | Windows 11 (Do Not Disturb goes through the shell's own undocumented QuietHoursSettings) |
| Ping | while a competitive game is in front, a ping a second to your router and to an internet host (1.1.1.1 by default); when the connection turns bad, the score pill shows "ping 180 · perda 3%" (or "rede local" when the router itself is slow). It measures your connection: Windows does not show a program the game server's address | |
| Steam downloads | games, updates and Workshop items Steam is downloading, on the pill with the game's icon, the percentage and a bar; the card lists every download with speed and time left; a notice when a game is ready to play. Read from Steam's own files, no login | Steam |
| Razer keyboard | for the Huntsman V3 HE TKL: the profile in use (followed in Synapse's log) with a notice when it changes, the live Snap Tap read from the keyboard with a button to turn it on or off, and a guard for CS2's competitive modes (Valve kicks Snap Tap there): a warning, or Snap Tap off for the match and back after | Razer Synapse 4 |
| Controller (DSX) | while DSX runs and has a DualSense: "Controller" in the menu with the battery; its card changes the light bar, the mic LED and adaptive trigger presets, or goes back to the DSX profile. Through DSX's own mod server (UDP) | DSX with incoming UDP on |
| Acervo (app bar) | while [Acervo](https://github.com/FelipeWASD83/acervo) is in front with its top bar under the island: the pill becomes Acervo's row of recent games (round pictures, a ring on the game Acervo shows, a green dot on the one running); a click shows that game in Acervo. Acervo hides its own row and lines its other pills up with the island. Through Acervo's local pipe | Acervo 1.3.0 or later |
| Peripherals (Gear Hub) | while [Gear Hub](https://github.com/FelipeWASD83/gear-hub) is open: the profile it applies shows on the pill for 2 s ("Profile cs2", with the game under it), also over a competitive game; notices for Snap Tap, DPI, devices connecting and disconnecting, low battery and lighting effects, each one with its own switch (what the Headphones module already tells is not repeated). "Peripherals" in the menu: the active profile, the saved profiles as buttons, the devices with their battery and a button that opens Gear Hub. Through Gear Hub's local pipe | Gear Hub 1.1.0 or later |
| Weather | Open-Meteo for the city you type in the settings: when the sky changes (clear, cloudy, fog, drizzle, rain, snow, storm) the collapsed island says so; the "Weather" ball opens the temperature, high and low and the next hours | |
| Sports | live scores from ESPN's open scoreboards: the leagues, teams and drivers you pick in the settings. A followed team's live game goes to the pill (crests, score, minute, "GOOOL" on your team's goal); a live race shows the leader and your drivers. "Sports" in the menu lists what is live, today, coming up and the latest results; its icon is the sport on now (ball, F1 car, racket...). Tennis (ATP, WTA) too | |
| PC reactions | short notices when something happens on the PC: something copied (a preview; password managers' private copies stay hidden), a download finished (click to show it, drag it out), a drive plugged in or out, the internet dropping or coming back, the microphone muted or unmuted, Do Not Disturb on or off. Each one can be turned off | |
| Screenshot | thumbnail of the screenshot, draggable into another program | |
| Render | notice when After Effects or Media Encoder finishes | |
| Notifications | Windows notifications on the island (experimental, off) | |
| Updater | looks for a new version in the GitHub releases | |

Hotkeys are changed in the settings window (`atalhosModulos` in the JSON); if another program already uses one, the
island tells you.

**Keys (AI and air):** you type them yourself, on the island (or in the settings window). They go to the Windows
Credential Manager (`Ilha/openai`, `Ilha/anthropic`, `Ilha/ar-do-quarto`) and never to a file.

**Claude limit:** the island reads what the Claude Code status line receives. In `~/.claude/settings.json`,
`statusLine.command` becomes `python "<island folder>/ferramentas/statusline_uso.py"`, and the status line you already
had goes to `modulos.limite.statuslineAnterior` in the island's `config.json` (the script calls it and passes on
whatever it shows). It only writes the limits to `%USERPROFILE%\.ilha\uso-claude.json`. Without the status line
running, the module shows that it has no data.

**Claude Code and Codex:** both work with nothing set up, from the files each one writes on the PC
(`~/.claude/sessions` and `~/.codex`). What you or they wrote in a conversation is never shown nor kept. For Claude Code
there is also `modulos.claude.arquivoEventos`: a JSON Lines file your own hooks write, which adds the step ("Editing
x.cs") to working, waiting and finished.

**Approving Claude Code permissions from the island:** it needs the hook in `~/.claude/settings.json`, under `hooks`:

```json
"PermissionRequest": [ { "matcher": "*", "hooks": [ { "type": "command",
  "command": "python \"<island folder>\\ferramentas\\hook_permissao.py\"", "timeout": 120 } ] } ]
```

Without the island open, or with it hidden (paused, competitive game, Do Not Disturb, full screen), the hook exits
right away and the regular Claude Code dialog goes on. The island waits for the click for `esperaSegundos` (default
45).

## Updates

"Check for updates" (or by itself, at most every 6 hours) looks at the repository releases. When it finds one, the
island shows it; click install and it downloads, checks the SHA-256, swaps the files and reopens. If the new version
does not open properly, it goes back to the previous one by itself. What it records lives in
`%USERPROFILE%\.ilha\atualizacao\` (`checagem.json`, `estado.json`, `resultado.json`, `atualizacao.log` and the copy
of the previous version in `anterior\`). The settings are never deleted.

## Settings

`%USERPROFILE%\.ilha\config.json` (icon menu, "Settings..." or "Open config.json"). Once saved, it applies right away.
If there is a typo, the island tells you and keeps the previous settings.

| Key | What it does |
|---|---|
| `language` | interface language: `"auto"` (default, follows Windows), `"pt"` or `"en"` |
| `colada` | `false` (default) floats; `true` docks to the top edge, notch style |
| `distanciaDoTopo` | distance from the top edge in floating mode (default 10) |
| `tamanho` | scale of the whole island (1 = normal, from 0.5 to 3) |
| `deslocamentoX`, `deslocamentoY` | pushes the island sideways or down |
| `sombra` | turns the shadow on or off |
| `atalho` | `mods` (1 Alt, 2 Ctrl, 4 Shift, 8 Win, added up) and `tecla` (key code; 32 = space) |
| `jogosCompetitivos` | list of `.exe` files for competitive mode |
| `modoCompetitivo` | what a competitive game in front does: `"placar"` (live score, default), `"esconder"` (only the timer stays) or `"nada"` (like any window) |
| `prioridades` | order between activities (an alert always goes on top) |
| `dividir` | show the second activity in the bubble |
| `pilulaVazia` | the empty pill when there is nothing to show, over any window (formerly `ociosaNaAreaDeTrabalho`) |
| `appsDeConteudo` | `.exe` files whose full screen is content (video, browser, presentation) and hides the island |
| `respeitarNaoPerturbe` | obey Do Not Disturb and Focus sessions |
| `alertaSegundos` | how long an alert stays open |
| `atrasoRecolherMs` | how long to wait after the mouse leaves before collapsing (default 600) |
| `bordaAdaptativa` | the light border that shows up on a dark background (on by default) |
| `relogio` | the time in the middle of the compact pill (on by default) |
| `menuEscondido` | ids of the entries hidden from the main menu (the settings window's Menu section: one box per entry); the module keeps working |
| `mola` | `amortecimento` (below 1 it overshoots and comes back) and `periodoMs` (speed) |
| `desenharNaGpu` | draw text on the graphics card (uses about 110 MB more; applies after reopening) |
| `pausada` | island paused |
| `iniciarComWindows` | open together with Windows (only works for the installed island) |

## Images and animations

The Claude and GPT logos, the videos of their animations and the headphone photos (for the "headphones connected"
animation) belong to third parties and **are not in this repository**. The island works without them (the image space
stays empty). The animations come from the videos in `videos\` through `python ferramentas\preparar_logos.py`, which
also draws the dots; the source of each headphone photo is in `src/Ilha/imagens/fones/FONTES.md`.

## For developers

Always build through `ferramentas\compilar.ps1` (it checks whether Smart App Control accepted the program). The self
tests of every module run without a window: `Ilha.exe --testar` (or `--testar <id>`). `Ilha.exe --teste-mouse` moves
the real cursor to reproduce the hover cases (only with nobody using the PC). How to write a module:
`src/Ilha/Modulos/README.md`. Publishing a version: `ferramentas\publicar-versao.ps1` (builds the package with the
SHA-256 and creates the release; it checks that the `.csproj` version matches the top of `CHANGELOG.md`). Details,
decisions and measurements are in `CLAUDE.md`.

**Private modules:** an optional `src/Ilha/local.props`, ignored by git, can add the sources of private modules to the
build on one PC. The public build (`ferramentas\compilar.ps1 -Publico`, which `publicar-versao.ps1` uses) skips it, so
the release only has what is in this repository.
