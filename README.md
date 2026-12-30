# ML-Control – Version 0.4.1 (Beta)

## New in 0.4.1 – band switching via Denkovi relay board
- **Setup → Relays (Denkovi):** ML-Control switches a Denkovi DAEnetIP2 itself via SNMP v1. Can be enabled per profile (e.g. only in the K3S profile). IP (default 192.168.10.160), community and OID configurable.
- Free band-to-relay assignment (default 160 m R1, 80 m R2, 40 m R3, 20 m R4, 15 m R5, 10 m R6). Bands without a relay keep the last relay or switch all off (selectable). Band changes made at the radio or by other CAT programs are followed as well.
- Safety: never switches while transmitting (change after RX); watchdog switches all relays off if the radio does not answer for 10 s (configurable); all relays off when ML-Control exits (optional). The relay state is read back after each switch and every 30 s.
- Status bar entry „● Relay R4 (20m)“; test buttons in the setup.


Status and control window for the **Elecraft K3/K3S**, the **Yaesu FT-2000/FT-2000D** and the **Icom IC-7300** via CAT/CI-V, with panadapter (RTL-SDR or the IC-7300 scope), 4O3A Antenna Genius and Power Genius XL integration, FlexRadio emulation, GhostLink audio server and browser remote control.

ML-Control is the successor of *K3 Control* (last version 0.4.0). Settings are taken over automatically on first start.

Runs on Windows 10/11 (.NET Framework 4.8 is already included there).

*Deutsche Fassung: README.de.md*

## Installation
- **Installer:** run `ML-Control_Setup_0.4.1.exe`. It installs to *Program Files\ML-Control*, creates a Start menu entry and optionally a desktop shortcut and a Windows firewall rule (private networks). Uninstall via *Settings → Apps*. Settings in `%AppData%\ML-Control` are kept.
- **Without installation:** copy `ML-Control.exe` anywhere and start it.
- An existing *K3 Control* installation can be uninstalled afterwards; its settings (`%AppData%\K3Control\settings.ini`) are copied once into the default profile of ML-Control.

Windows may show “Windows protected your PC” because the files are not signed: *More info → Run anyway*.

## Radio
**Setup → Radio:** choose *Elecraft K3 / K3S*, *Yaesu FT-2000 / FT-2000D* or *Icom IC-7300*, COM port and baud rate (K3: `CONFIG:RS232`, FT-2000: menu `CAT RATE`, IC-7300: `CI-V USB Baud Rate`), check with **Test**.

### Icom IC-7300 (new in 0.2.0)
- USB cable; on the radio *MENU → SET → Connectors → CI-V*: **CI-V USB Baud Rate 115200** (required for scope data), **CI-V Address 94h** (adjustable in setup), **CI-V USB Port “Unlink from [REMOTE]”**.
- **Waterfall from the radio's scope** (CI-V 27): the panadapter and the Flex emulation (Maestro/AetherSDR) show the IC-7300 spectrum – no RTL-SDR needed. The scope is set to center mode; its span (±2.5 kHz … ±500 kHz) follows the widest span requested by the panel or a Flex client.
- Via CI-V: VFO A/B, swap, A=B, split, mode incl. USB-D/LSB-D as DATA, filter width, band keys (last frequency per band), S meter, PO/SWR, power, AF/RF gain, squelch, preamp, ATT, NB and level, NR, notch, AGC, RIT/XIT, PTT, tuner, break-in, VOX, lock, CW speed, mic, compressor, monitor, free CW text (CI-V 17), power on/off.
  Not available via CI-V (greyed out): ANT/RX ANT, APF, AGC OFF, IF shift, sub RX/diversity, XFIL, data sub-mode, TX test, meter select, VFO link, CWT, SPOT, BSET.
- Tested against a CI-V simulator – please verify on the real radio: scope level scaling, PO/SWR scale, filter widths, power on via CI-V.

### Yaesu FT-2000
Supported via CAT: VFO A/B, A↔B, A→B, split, mode (PKT-U/PKT-L as DATA), WIDTH/NARROW (filter buttons and bandwidth slider), band buttons, S-meter, PO/SWR during TX, power (5–100 W; FT-2000D 200 W), AF/RF gain, squelch, IPO/AMP (PRE), ATT, NB, DNR, DNF, manual notch, APF, AGC, antenna 1/2 and RX ANT, clarifier (RIT/XIT), TX/RX, tuner, break-in, VOX, lock, CW speed, mic gain, processor, monitor.

Not available on the FT-2000 via CAT (greyed out): sub RX/diversity, XFIL, data sub-mode, NB level, IF shift, TX test, meter switching, VFO link, CWT, SPOT, BSET. Free CW text is not possible via FT-2000 CAT – CW text from the browser or CWX from Maestro uses the WinKey or the CW keying line.

**POWER** button (top, FT-2000 only) and *File → Radio power on/off* (Ctrl+Shift+P) switch the radio on/off via CAT (PS); switching off from the PC asks for confirmation.

Bandwidth is set with the WIDTH control (NAR is switched off, because it selects a fixed menu width). The width per WIDTH position follows the values listed in the manual – please report deviations.

Approximations (please report deviations on the real radio): PO, SWR and power use the raw 0–255 scale of the radio.

Without an SDR stick the panadapter is simply switched off. The Flex emulation then provides an empty panadapter (noise floor, black waterfall) so that Maestro/AetherSDR show slice, frequency marker, S-meter, audio and transmit as usual.

## Several radios at the same time (profiles)
**File → Start another instance …** starts a second window with its own profile (e.g. FT-2000 next to the K3). Each profile has its own settings file `settings_NAME.ini`; the window title shows radio and profile. A shortcut with `ML-Control.exe /profile:FT2000` starts a profile directly.

The instances must not use the same resources: COM ports, web server port, GhostLink instance/ports – and the **Flex emulation needs its own IP address per instance** (Setup → Flex emulation → Network), because TCP/UDP 4992 can be used only once per address. Windows can add a second IP address to the network adapter for this.

## Language
English is the default for new installations. Switch under **View → Language** or **Setup → Radio → Language / Sprache**; takes effect immediately.

## Operation
| Action | Effect |
|---|---|
| Mouse wheel over display/knob | Tune VFO A |
| Mouse wheel over VFO B | Tune VFO B |
| Turn the knob with the mouse | Tune VFO A |
| Arrow keys / PgUp/PgDn | VFO A by 1 / 10 steps |
| Double-click a frequency | Direct entry (kHz) |
| PWR slider | Drag or mouse wheel, sent on release |
| MORE ▼ | Function bar with all CAT functions |

## Modules
- **FlexControl** (via SerialLoom/TCP), **panadapter** (RTL-SDR via rtl_tcp), **Antenna Genius**, **Power Genius XL**.
- **Flex emulation (beta):** PGXL band following; AetherSDR/Maestro as control clients incl. audio, band/mode/filter, slice B = VFO B (split), CWX, click-to-tune; transmit (PTT, mic, TUNE, CW key/paddle) with safety timeouts. Log: `%AppData%\ML-Control\flexemu_*.log`.
- **GhostLink server** and **web server** (remote control with audio, PTT and CW; HTTPS/password via reverse proxy).

## Version history
- **ML-Control 0.4.0** – File → Manage instances: list of all profiles (radio, connection, Flex IP, status) with start, new profile, settings, rename, delete; new-profile dialog with a radio list grouped by manufacturer and search; same picker in Setup → Radio, fed from a central radio table; a profile can only be opened once; start option /setup. IC-7300 look: black screen with white text like the radio's touchscreen, boxed status icons, FIL1–3, white accents; mode row incl. CW-R, RTTY and DATA; P.AMP cycles off/P.AMP1/P.AMP2; unavailable K3 functions are hidden.
- **ML-Control 0.3.0** – FT-2000 look (turquoise VFD-style display, FT labels, unused K3 keys hidden, no panadapter area); PRE cycles IPO/AMP1/AMP2, ATT cycles 6/12/18 dB; TUNE tunes the internal ATU, ATU toggles it; fixed A/B, A→B, TUNE and other keys on FT-2000/IC-7300 (were sent as SWR query); toggles send the right value on the first click.
- **ML-Control 0.2.1** – Flex emulation with a fixed IP listens only on that address, so two instances can run side by side (set a fixed IP in both).
- **ML-Control 0.2.0** – Icom IC-7300 via CI-V incl. waterfall from the radio scope (panel and Flex clients); baud rates 57600/115200.
- **ML-Control 0.1.1** – FT-2000 power on/off; bandwidth via WIDTH without NAR.
- **ML-Control 0.1.0** – renamed from K3 Control; Yaesu FT-2000 support; profiles and second instance from the program; empty panadapter for Flex clients without SDR.
- **K3 Control 0.4.0** – English/German, installer. **0.3.x** – transmit via Flex clients. **0.2.x** – Flex emulation for control clients. **0.1.x** – K3 panel, FlexControl, panadapter, AG, PGXL, GhostLink, web server.

## Credits
K3S/K3/KX3/KX2 Programmer's Reference; FT-2000 Series CAT Operation Reference Book; IC-7300 CI-V Reference Guide. DSEG font © keshikan, SIL Open Font License 1.1. Opus codec: Concentus (libopus port), BSD license. Browser decoder: opus-decoder (wasm-audio-decoders) © Ethan Halsall, MIT license.

## License
ML-Control is licensed under the GNU General Public License v3 (`LICENSE`). Third-party components and their licenses: `THIRD-PARTY-NOTICES.md`.
