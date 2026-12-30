# ML-Control – Version 0.4.1 (Beta)

## Neu in 0.4.1 – Bandumschaltung über Denkovi-Relaiskarte
- **Setup → Relais (Denkovi):** ML-Control schaltet die Denkovi DAEnetIP2 per SNMP v1 selbst um (ersetzt die Relaisfunktion des Node-RED-Flows „K3S CAT Master“). Ein-/ausschaltbar und je Profil gespeichert – z. B. nur im K3S-Profil aktiv. IP (vorbelegt 192.168.10.160), Community und OID einstellbar.
- **Bandzuordnung** frei wählbar, Vorgabe 160 m → R1, 80 m → R2, 40 m → R3, 20 m → R4, 15 m → R5, 10 m → R6. Bänder ohne Relais (WARC, 60 m, 6 m, außerhalb der Bänder): letztes Relais bleibt an oder alle aus (wählbar).
- Das Band wird laufend vom Funkgerät gelesen, daher wird auch umgeschaltet, wenn das Band am Gerät oder aus einem anderen CAT-Programm gewechselt wird. Umschaltung erst, wenn das Band ca. 0,25 s stabil ist; immer nur ein Relais gleichzeitig.
- **Sicherheit:** nie während des Sendens umschalten (der Wechsel erfolgt nach Rückkehr auf RX); Watchdog – antwortet das Funkgerät länger als 10 s (einstellbar) nicht, gehen alle Relais aus; beim Beenden von ML-Control alle Relais aus (abschaltbar). Der Relaiszustand wird nach jedem Schalten und alle 30 s zurückgelesen, mehrere aktive Relais werden als Fehler gemeldet.
- **Statusleiste:** „● Relais R4 (20m)“ – grün bestätigt, orange unbestätigt bzw. „wartet auf RX“, rot bei Fehler (Details im Tooltip).
- Testknöpfe im Setup: Status lesen, R1–R6, Alle aus. Solange das Setup offen ist, schaltet ML-Control nicht selbst.


## Neu in 0.4.0 – Instanzen verwalten
- **Datei → Instanzen verwalten …** ersetzt „Weitere Instanz starten“: Liste aller Profile mit Funkgerät, Anschluss, Flex-IP und Status (dieses Fenster / läuft / bereit). Starten (auch per Doppelklick), Neues Profil, Einstellungen (startet das Profil mit geöffnetem Setup), Umbenennen, Löschen.
- **Neues Profil …:** Funkgerät aus einer nach Hersteller gruppierten Liste mit Suchfeld; rechts Schnittstelle, Baudrate, Leistung, Wasserfall-Quelle und die nötigen Einstellungen am Gerät. Optional Audio-, Web- und GhostLink-Einstellungen aus dem Standardprofil übernehmen (Webport wird auf den nächsten freien gesetzt). Danach startet die neue Instanz direkt mit geöffnetem Setup.
- **Setup → Funkgerät:** dieselbe gruppierte Geräteauswahl statt der Ausklappliste. Alle Gerätedaten kommen aus einer zentralen Gerätetabelle – neue Transceiver erscheinen dort automatisch.
- Ein Profil lässt sich nur noch einmal öffnen (verhindert doppelte COM-Port-, Flex- und Webport-Belegung).
- Startoption `/setup` öffnet nach dem Start gleich das Setup.
- **Eigene Optik für den IC-7300:** schwarzer Bildschirm mit weißer Schrift wie der Touchscreen des Geräts, Statusanzeigen als umrandete Kästchen (P.AMP, ATT, NB, NR, AN, MN, AGC, SPLIT, RIT, ΔTX, TUNER, VOX), Filterkennung FIL1–3, weiße statt bernsteinfarbene Akzente. Modusreihe LSB/USB/CW/CW-R/RTTY/AM/FM/DATA (DATA schaltet USB-D/LSB-D), FIL1/FIL2/FIL3 statt 250/400/2400, P.AMP schaltet durch (aus → P.AMP1 → P.AMP2), AGC F/M/S, AN/MN, TUNE/TUNER, NB-Level. Nicht vorhandene K3-Funktionen (ANT, RX ANT, APF, AGC OFF, SHIFT, SUB RX, DIVERS., XFIL, DATA-Untermodus, METER, TX TEST, VFO LINK, CWT, SPOT, BSET) werden ausgeblendet. RTTY ist jetzt ein eigener Modus (auch gegenüber Maestro).

## Neu in 0.3.0 – FT-2000-Ansicht und Fehlerbehebungen
- **Eigene Optik für den FT-2000:** türkises Display im Stil des FT-2000-VFD, VFO B in Orange, Anzeigen IPO/AMP1/AMP2, ATT 6/12/18, NB, DNR, DNF, ANT, RX ANT, SPLIT, RIT, XIT, ATU, LOCK. FT-Bezeichnungen (DNR, DNF, BK-IN, PROC, PKT, AGC F/M/S). Tasten ohne FT-2000-Gegenstück werden ausgeblendet statt ausgegraut. Kein Panadapter-Bereich beim FT-2000 (kommt später mit einem SDR-Empfänger).
- **PRE/ATT schalten durch:** IPO → AMP1 → AMP2 und ATT aus → 6 → 12 → 18 dB, mit Anzeige im Display und an Maestro (RF-Gain).
- **TUNE** schaltet den Tuner ein und stimmt ab; die Taste leuchtet nur während des Abstimmens. **ATU** schaltet den Tuner ein/aus.
- **Fehler behoben:** A/B, A→B, TUNE, ATU-Abstimmung und weitere Tasten wurden beim FT-2000 und IC-7300 als SWR-Abfrage gesendet und taten nichts. Umschalter (ATU, DNF, NOTCH, BK-IN) senden jetzt beim ersten Klick den richtigen Wert; DNR wurde vertauscht gesendet.
- AGC MID beim FT-2000.

## Neu in 0.2.1
- Fehler behoben: Die Flex-Emulation einer zweiten Instanz blieb rot, weil die erste Instanz TCP 4992 (und UDP 4992/4991) auf allen Netzwerkadressen belegte. Ist im Setup (Flex-Emulation → Netzwerk) eine IP fest eingetragen, lauscht die Instanz jetzt nur noch auf dieser Adresse. **Bei zwei Instanzen in beiden eine eigene, feste IP eintragen.** Ohne feste IP („automatisch“) wird wie bisher auf allen Adressen gelauscht (z. B. auch über VPN).
- Die Fehlermeldung (Tooltip auf „Flex-Emu“ in der Statusleiste) nennt jetzt die Ursache.

## Neu in 0.2.0 – Icom IC-7300
- **Icom IC-7300** (nicht MK2) als drittes Funkgerät (Setup → Funkgerät). Anschluss per USB-Kabel, CI-V über den virtuellen COM-Port. Am Gerät: *MENU → SET → Connectors → CI-V*: **CI-V USB Baud Rate 115200** (für die Scope-Daten nötig), **CI-V Address 94h** (im Setup einstellbar), **CI-V USB Port „Unlink from [REMOTE]“**. CI-V USB Echo Back und Transceive dürfen beliebig stehen.
- **Wasserfall aus dem Geräte-Scope** (CI-V 27): Der Panadapter in ML-Control und die Flex-Emulation (Maestro/AetherSDR) zeigen das Spektrum des IC-7300 – kein RTL-SDR nötig. ML-Control stellt den Scope auf Center-Modus und wählt die Scope-Spanne (±2,5 kHz … ±500 kHz) passend zur größten angeforderten Spanne von Panel und Flex-Client. Der Panadapter läuft beim IC-7300 auch dann für die Flex-Clients, wenn er im Fenster ausgeblendet ist.
- **Per CI-V:** VFO A/B (B per 25h), A↔B, A=B, Split, Betriebsart inkl. USB-D/LSB-D als DATA, Filterbreite (Filtertasten/Regler, 50 Hz … 3,6 kHz, AM 200 Hz … 10 kHz), Bandtasten (letzte Frequenz je Band, sonst Vorgabe), S-Meter, PO/SWR beim Senden, Leistung, AF/RF-Gain, Squelch, PRE (P.AMP1), ATT 20 dB, NB und NB-Pegel, NR, Auto- und manuelles Notch, AGC FAST/SLOW, RIT/XIT, TX/RX, Tuner (ein/aus, TUNE), Full Break-in, VOX, Lock, CW-Tempo, Mic, Kompressor, Monitor, **freier CW-Text über CI-V 17** (aus Browser und Maestro-CWX), **Ein/Aus** (Taste POWER, Strg+Umschalt+P).
  Nicht per CI-V vorhanden (ausgegraut): ANT/RX ANT (nur eine Antenne), APF, AGC OFF, IF-Shift, Sub-RX/Diversity, XFIL, Daten-Untermodus, TX-Test, Meterumschaltung, VFO-Link, CWT, SPOT, BSET.
- CI-V ist halbduplex: Befehle werden einzeln gesendet, der nächste erst nach der Antwort des Geräts. Abfrageintervall 100 ms ist passend.
- Neue Baudraten 57600 und 115200 im Setup; „Weitere Instanz starten“ kennt den IC-7300 (Profil mit 115200 Bd).
- Getestet mit einem CI-V-Simulator – bitte am echten Gerät prüfen: Scope-Pegel (Wert 0–160 → dB, ggf. mit REF/RANGE nachstellen), PO-/SWR-Skala, Filterbreiten, Einschalten per CI-V.

## Neu in 0.1.1
- FT-2000: Taste **POWER** (oben, nur FT-2000) und *Datei → Funkgerät ein/aus* (Strg+Umschalt+P) schalten das Gerät per CAT (PS) ein bzw. aus. Ausschalten am PC mit Rückfrage; beim Einschalten wird PS1 nach gut einer Sekunde wiederholt (das erste Zeichen weckt nur die CAT-Schnittstelle). Statusleiste zeigt „Funkgerät aus“.
- FT-2000: Bandbreite nur noch über den WIDTH-Regler (SH), NAR wird dabei ausgeschaltet – NAR schaltet auf eine feste Menü-Breite um, mit der WIDTH anders wirkt (deshalb landete 400 Hz bei 25 Hz). Zuordnung je WIDTH-Stellung nach den Breiten im Handbuch: CW/RTTY/PKT 25 Hz … 2,4 kHz, SSB 200 Hz … 4 kHz, Mitte (16) = 2,4 kHz.


**ML-Control ist der Nachfolger von K3 Control.** Neu: Yaesu FT-2000/FT-2000D, Icom IC-7300 mit Scope-Wasserfall, Profile mit zweiter Instanz direkt aus dem Programm. Die Einstellungen von K3 Control werden beim ersten Start übernommen.

## Neu in ML-Control 0.1.0
- **Funkgerät wählbar** (Setup → Funkgerät): Elecraft K3/K3S oder Yaesu FT-2000/FT-2000D. Baudrate beim FT-2000 = Menü CAT RATE.
- **FT-2000 per CAT:** VFO A/B, A↔B, A→B, Split, Betriebsart (PKT-U/PKT-L als DATA), WIDTH/NARROW (Filtertasten, Bandbreitenregler), Bandtasten, S-Meter, PO/SWR beim Senden, Leistung (FT-2000D bis 200 W), AF/RF-Gain, Squelch, IPO/AMP (PRE), ATT, NB, DNR, DNF, manuelles Notch, APF, AGC, ANT 1/2 und RX ANT, Clarifier (RIT/XIT), TX/RX, Tuner, Break-in, VOX, Lock, CW-Tempo, Mic, Processor, Monitor.
  Nicht per CAT verfügbar (ausgegraut): Sub-RX/Diversity, XFIL, Daten-Untermodus, NB-Pegel, IF-Shift, TX-Test, Meterumschaltung, VFO-Link, CWT, SPOT, BSET. Freier CW-Text geht beim FT-2000 nicht über CAT – CW-Text aus dem Browser bzw. CWX aus Maestro läuft über WinKey bzw. CW-Tastleitung.
  Näherungen (bitte Abweichungen am echten Gerät melden): Bandbreite aus WIDTH/NARROW geschätzt; PO, SWR und Leistung auf der Rohskala 0–255 des Geräts.
- **Ohne SDR** wird der Panadapter abgeschaltet. Die Flex-Emulation liefert dann einen leeren Panadapter (Grundrauschen, schwarzer Wasserfall), damit Maestro/AetherSDR Slice, Frequenzmarke, S-Meter, Audio und Senden normal zeigen.
- **Profile / zweite Instanz:** Datei → Weitere Instanz starten … (eigene Einstellungsdatei `settings_NAME.ini`; Fenstertitel zeigt Funkgerät und Profil). Direkt per Verknüpfung: `ML-Control.exe /profile:FT2000`.
  Die Instanzen dürfen sich nicht ins Gehege kommen: COM-Ports, Webserver-Port, GhostLink-Instanz/Ports – und die **Flex-Emulation braucht je Instanz eine eigene IP-Adresse** (Setup → Flex-Emulation → Netzwerk), da TCP/UDP 4992 pro Adresse nur einmal belegt werden kann. Windows kann dem Netzwerkadapter dafür eine zweite IP geben.
- Programmname ML-Control, Einstellungen und Logs unter `%AppData%\ML-Control`, Installationsprogramm `ML-Control_Setup_0.4.1.exe`.

---

# Bisherige Versionen (K3 Control)


Status- und Bedienfenster für den Elecraft K3/K3S per CAT. Läuft unter Windows 10/11 (.NET Framework 4.8 ist dort bereits vorhanden). Installation per `ML-Control_Setup_0.4.1.exe` oder ohne Installation durch einfaches Kopieren der EXE.

*English version: README.md*

## Start
`bin\K3Control.exe` an einen beliebigen Ort kopieren und starten.
Beim ersten Start zeigt Windows eventuell „Der Computer wurde durch Windows geschützt“ (die EXE ist nicht signiert): „Weitere Informationen“ → „Trotzdem ausführen“.

Danach **Setup → Schnittstelle**: COM-Port und Baudrate wählen (muss zu `CONFIG:RS232` am K3 passen), mit **Test** prüfen, mit **OK** übernehmen.

## Bedienung
| Aktion | Wirkung |
|---|---|
| Mausrad über Anzeige/Knopf | VFO A abstimmen |
| Mausrad über VFO B | VFO B abstimmen |
| Knopf mit der Maus drehen | VFO A abstimmen (40 Schritte/Umdrehung) |
| Pfeiltasten / Bild↑↓ | VFO A um 1 / 10 Schritte |
| 10 Hz / 100 Hz / 1 kHz | Abstimmschritt |
| Doppelklick auf eine Frequenz | Frequenz direkt eingeben (kHz) |
| PWR-Regler | ziehen oder Mausrad, gesendet wird beim Loslassen |
| Ansicht → Originalgröße / Kompakt | Fenster auf 100 % / 60 % |
| FlexControl | siehe unten |

Das Fenster lässt sich beliebig verkleinern/vergrößern, die Frontplatte skaliert proportional mit.

## Anordnung der Module
Ansicht → Panadapter-Position: Rechts (Standard), Links, Oben, Unten; Strg+L schaltet weiter.
Rechts/Links: Panadapter neben dem K3, Antenna Genius und Power Genius XL als gemeinsame Leiste
darunter – flaches, breites Fenster. Oben/Unten: alles untereinander, Panadapter ganz oben bzw.
ganz unten. Die Fenstergröße wird je Position gespeichert.

## Funktionsleiste (MEHR ▼) – neu in 0.1.10
Taste MEHR unter RIT klappt unter dem K3 eine Leiste auf (Zustand wird gespeichert):
- Empfang: AF-Gain (AG), RF-Gain (RG), Squelch (SQ), NB-Level (NL); AGC slow/fast (GT), AGC OFF (SWH27),
  Sub-RX (SB), Diversity (DV), XFIL (SWT29)
- Filter/CW: Bandbreite (BW), IF-Shift (IS), CW-Tempo (KS), Pitch (CW, nur Anzeige); Notch (SWT32),
  Manual Notch (SWH32), APF (AP), QSK (SWH10), CW-REV (MD7), Data-Untermodus (DT)
- Senden: Mic (MG), Compression (CP), Monitor (ML), TX-Meter; VOX (VX), TUNE (SWH16), ATU-Tune (SWT19),
  ATU ein/Bypass (SWH19), Meter RF/ALC (TM), TX-Test (SWH18)
- VFO/RIT: RIT-Ablage (Mausrad), RIT (RT), XIT (XT), −/+ (RD/RU), CLR (RC), Lock (LK), VFO-Link (LN),
  CWT (SWT40), Seitenband tauschen (MD), SPOT (SWT42), BSET (SWH11)
Regler: ziehen oder Mausrad. Die Werte werden nur abgefragt, solange die Leiste offen ist.

## TX-Metering
Beim Senden zeigt der Balken im LCD statt des S-Meters die Leistung (BG, TM0, Skala in W) oder ALC (BG, TM1),
darunter steht, was angezeigt wird, plus SWR (SW). Klick auf den Balken schaltet PWR/ALC um (wie METER am K3).
Die Watt-Skala ist eine Näherung aus den Balken (10 W je Balken bei Max. Leistung > 12 W, sonst 1 W).

## GhostLink-Server (0.1.11)
Setup → Audio / GhostLink. K3 Control nimmt das RX-Audio der Soundkarte (micro KEYER II: USB Audio CODEC) selbst auf
und stellt es wie ein GhostLink-2.0-Server bereit: TX-Port (RX-Audio, Stream 1) und RX-Port (Mikrofon, Stream 2),
Rahmen [uint32 LE Länge][Stream-ID][Opus], Opus mono 48 kHz, 20 ms. Ports aus dem Instanznamen wie GhostLink
(FNV-1a, „K3s“ → 5481/5482). Pro Port ein Client, ein neuer ersetzt den alten.
- Die GhostLink.exe-Instanz mit demselben Namen beenden; andere Instanzen (zweites Radio) laufen weiter.
- Sind die Ports belegt, steht das im Setup und in der Statusleiste (● GhostLink rot).
- Audio unter Windows über WinMM (geteilter Modus). „(Testton 700 Hz)“ und „(Keine Ausgabe)“ zum Prüfen ohne Soundkarte.
- Opus-Codec: Concentus (C#-Portierung von libopus, BSD-Lizenz, lib/Concentus), in die EXE einkompiliert.

## Webserver / Fernbedienung im Browser (0.1.12)
Setup → Webserver. Aufruf im LAN: http://<Stations-PC>:8080 – von außen über Caddy (HTTPS + basic_auth):
    k3.dd2ml.de {
        basic_auth {
            ulli <Hash von caddy hash-password>
        }
        reverse_proxy <Stations-PC>:8080
    }
- Es werden nur Verbindungen aus „Erlaubte Adressen“ angenommen (Standard 192.168.0.0/16, CIDR-Liste); 127.0.0.1 immer.
- Der Browser zeigt dieselbe Oberfläche wie das Programm (im Programm gezeichnet, nur geänderte Bildteile werden
  übertragen: PNG, Panadapter als JPEG). Maus, Mausrad, Touch, Pfeiltasten wie lokal; Doppelklick auf eine Frequenz
  öffnet die Eingabe im Browser.
- Einer bedient, weitere Browser schauen zu („Bedienung übernehmen“ in der Fußzeile).
- Wird die Verbindung des Bedienenden getrennt, während gesendet wird, schickt K3 Control sofort RX;.
- Bandbreite: Bilder/s und JPEG-Qualität im Setup (8 Bilder/s ≈ 0,2–0,5 Mbit/s, je nach Wasserfall).

## Audio, PTT und CW im Browser (0.1.13)
Setup → Fernbetrieb.
- RX-Audio: Taste „🔊 Audio“ in der Fußzeile, Lautstärke-Regler, Pegelanzeige. Opus 12–48 kbit/s (Standard 24),
  im Browser mit opus-decoder (wasm-audio-decoders, MIT) dekodiert, ca. 80–120 ms Puffer.
  Audioquelle ist dieselbe Soundkarte wie beim GhostLink-Server (Reiter „Audio / GhostLink“) – beides läuft gleichzeitig.
- Mikrofon/PTT: Taste „PTT“ gedrückt halten oder Leertaste. Browser geben das Mikrofon nur über HTTPS frei
  (https://k3.dd2ml.de). Mikrofon-Audio wird nur während PTT übertragen (16 kHz PCM, ca. 256 kbit/s).
  PTT per CAT (TX;/RX;) oder RTS/DTR am wählbaren COM-Port (z. B. PTT-Port des microHAM-Routers).
  Sicherungen: Haltesignal alle 0,3 s (fehlt es 1,2 s → RX), maximale Sendezeit (Standard 180 s),
  Fenster verlässt den Vordergrund / Verbindung weg / anderer übernimmt die Bedienung → RX.
- CW: Taste „CW“ öffnet die CW-Leiste: Text + Enter, F1–F8 (Makros im Setup), Tempo −/+, Esc/Stop bricht ab.
  Gesendet wird über den WinKey des micro KEYER II (wählbarer COM-Port, 1200 Bd 8N2). Der Port wird erst beim
  ersten CW-Text geöffnet und beim Ende der Fernbedienung wieder freigegeben (solange kann der Logger ihn nicht nutzen).

## Flex-Emulation für Bedien-Clients (0.2.0, Stufe 1)
Neben Zubehör (PGXL) können sich Bedien-Clients wie AetherSDR mit dem nachgebildeten Radio verbinden:
- „client gui“ übernimmt Slice 0 (VFO A, bei Split Slice 1 = VFO B), Panadapter 0x40000000 und Wasserfall 0x42000000.
- Panadapter und Wasserfall kommen vom RTL-SDR (VITA-49 PCC 0x8003/0x8004, Breite/Höhe/fps wie vom Client gewünscht),
  Messwerte LEVEL/FWDPWR/SWR/ALC aus dem K3 (0x8002), RX-Audio als Opus 24 kHz stereo, 10 ms (0x8005).
- Abstimmen, Mode, Filter, NB/NR/ANF, AF-Gain, AGC, RIT/XIT, Antennen, RF-Power, Mic, Kompressor, VOX, CW-Tempo → K3-CAT.
- Version „auto“: übernimmt die Version eines echten Flex im LAN (Maestro/SmartSDR verlangen exakt dieselbe Version).
- Noch nicht: Senden über den Client (xmit, TX-Audio, CWX) – folgt in 0.2.1; DAX/IQ, SmartLink, Firmware-Update gibt es nicht.

## Verwendete CAT-Befehle (K3S/K3/KX3/KX2 Programmer's Reference)
- Initialisierung: `AI0;` `K31;` `RVM;`
- Polling: `FA;` `SM;` `TQ;` (Intervall), `FB;` `MD;` `BW;` `PC;` (3× Intervall), `BN;` `PA;` `RA;` `NB;` `AN;` `AR;` `IF;` `DS;` (1 s)
- Frequenz `FAnnnnnnnnnnn;` / `FB…`, Mode `MDn;`, Filter `BW0025;` / `BW0040;` / `BW0240;`, Band `BNnn;`
- PRE `PA0/1;`, ATT `RA00/01;`, NB `NB0/1;`, NR `SWT34;` (Status aus `DS`), ANT `AN1/2;`, RX ANT `AR0/1;`, RIT `RT0/1;`
- A/B `SWT11;`, A→B `SWT13;`, SPLIT `FT1;` / `FR0;`, Leistung `PCnnn;`

## FlexControl (Remote-VFO-Knopf)
Setup → Schnittstelle → Reiter **FlexControl**: „FlexControl verwenden“ anhaken, Anschluss wählen, Tasten belegen.

- Knopf: stimmt das aktuelle Ziel ab – VFO A, VFO B oder RIT. Das Ziel ist im Display mit **FC** markiert.
  RIT wird per `RO±nnnn;` gesetzt (Schritt max. 100 Hz), „RIT löschen“ sendet `RC;`.
- Beschleunigung: Der FlexControl meldet schnelles Drehen als `U02;` … `U06;` → 2/4/8/12/20 Schritte.
- AUX-Tasten 1–3, jeweils kurz (`X1S`), doppelt (`X1C`) und lang (`X1L`), frei belegbar.
- Zusätzlicher frei wählbarer Code (z. B. Druck auf den Drehknopf, falls das Gerät dafür etwas sendet).
- **Monitor**: zeigt live, was vom FlexControl ankommt – damit lässt sich die Strecke testen.
- Statusleiste: „● FlexControl“ grün = verbunden.

### FlexControl am Heim-PC, K3 Control am Stations-PC (über SerialLoom)
**Heim-PC** (FlexControl steckt hier):
1. SerialLoom → Bridge
2. Seite A: COM-Port des FlexControl, 9600 Baud
3. Seite B: TCP-Server, `0.0.0.0`, z. B. Port `7001` (Windows-Firewall freigeben)

**Stations-PC**, eine von zwei Möglichkeiten:
- **direkt:** im Reiter FlexControl als Anschluss `tcp:<IP-Heim-PC>:7001` eintragen – auf dem Stations-PC ist dafür kein SerialLoom nötig.
- **über virtuellen COM-Port:** SerialLoom → Bridge, Seite A neuer virtueller Port (z. B. COM21), Seite B TCP-Client auf `<IP-Heim-PC>:7001`; in K3 Control dann COM21 wählen.

Kann der Stations-PC den Heim-PC nicht erreichen (Router/NAT), die Richtung umdrehen:
Heim-PC Seite B = **TCP-Client** zum Stations-PC, Stations-PC: Bridge virtueller Port (COM21) ↔ **TCP-Server** Port 7001, in K3 Control COM21 wählen.

SerialLoom überträgt rohe Bytes ohne Verschlüsselung – nur im LAN oder über VPN verwenden.

## Panadapter (RTL-SDR)
Ansicht → **Panadapter** (Strg+P) blendet über der Frontplatte Spektrum und Wasserfall im P3-Stil ein.

### Anschluss am K3
RX ANT OUT → Splitter (oder T-Stück) → ein Ausgang an RX ANT IN, der andere an den SDR-Stick.
RX ANT muss eingeschaltet sein (Option „RX ANT am K3 automatisch einschalten“). Der Weg liegt hinter dem
Sende-/Empfangsumschalter, beim Senden kommt am Stick kein HF an. Ist RX ANT aus, zeigt der Panadapter einen Hinweis.

### Stick und rtl_tcp (Nooelec NESDR SMArt v5)
1. WinUSB-Treiber für den Stick mit **Zadig** installieren (einmalig).
2. `rtl_tcp.exe` aus einem aktuellen RTL-SDR-Treiberpaket für Windows besorgen (z. B. Release von rtl-sdr-blog).
3. Setup → Reiter **Panadapter**: Pfad zu rtl_tcp.exe eintragen, „rtl_tcp automatisch starten“ anhaken, **Test**.

K3 Control startet rtl_tcp dann selbst (127.0.0.1:1234) und beendet es beim Schließen.
Unter 24 MHz wird automatisch **Direct Sampling (Q-Branch)** eingeschaltet, auf 6 m arbeitet der Stick im normalen I/Q-Betrieb.
Optional: Upconverter-Offset (z. B. Ham It Up: 125 MHz), PPM-Korrektur, Spektrum spiegeln (falls Signale seitenverkehrt erscheinen).

### Bedienung
| Element | Funktion |
|---|---|
| Klick in Spektrum/Wasserfall | VFO A auf diese Frequenz |
| Mausrad über Spektrum/Wasserfall | VFO A abstimmen |
| Mausrad über SPAN/REF/RANGE/AVG | Wert ändern |
| SPAN − / + | 10 kHz … 1,6 MHz |
| REF − / +, AUTO | Referenzpegel (AUTO setzt das Rauschen ins untere Fünftel) |
| RNG − / + | Darstellungsbereich in dB |
| AVG | Mittelung 1/2/4/8/16 |
| CENTER / FIXED | VFO immer in der Mitte bzw. fester Ausschnitt (springt nach, wenn der VFO den Rand erreicht) |
| PEAK | Spitzenwerte halten |

Rote Marke = VFO A, blau = Durchlassbereich (aus Mode und Bandbreite), gelb gestrichelt = VFO B bei SPLIT.
Beim Senden hält die Anzeige an. Pegel sind relativ (dBFS), nicht in dBm kalibriert.

## Antenna Genius (4O3A)
Setup → Reiter **Antenna Genius**: „verwenden“ anhaken, **Suchen** (oder IP eintragen), Radioport **A** oder **B** wählen, **Test**.
Unter der Frontplatte erscheint dann eine Antennenleiste mit den Antennennamen aus dem AG.

- **Bandumschaltung wie bei einem FlexRadio:** Aus der Frequenz von VFO A wird das AG-Band ermittelt (Bandgrenzen aus der
  Bandliste des AG) und per `port set <A/B> auto=0 source=MANUAL band=<n>` gemeldet. Während des Sendens wird nicht umgeschaltet.
- **Antennen pro Band:** Linksklick wählt die Antenne für RX und TX, Rechtsklick nur für RX (z. B. Beverage).
  Die Wahl wird je Band und Port gemerkt und beim nächsten Bandwechsel wieder eingestellt.
- Grau = für dieses Band im AG nicht freigegeben oder am anderen Radioport belegt. Gelber Rahmen = TX (und RX), grüner Rahmen = nur RX.
- Bekommt der AG das Band bereits per BCD (z. B. vom microHAM), „Band … an den AG senden“ abschalten – die Antennen-Erinnerung arbeitet dann mit dem Band, das der AG meldet.
- Verbindung: TCP-API des AG, Port 9007 (Befehle `antenna list`, `band list`, `port get/set`, `sub port all`, `ping`).

## Power Genius XL (4O3A)
Setup → Reiter **Power Genius XL**: „verwenden“ anhaken, IP-Adresse (Port 9008), **Test**.
Unter der Antennenleiste erscheint die PGXL-Leiste:

- Zustand (STANDBY grau, OPERATE grün, TX A/B rot, STARTUP blau), Band und Bandquelle für Port A und B
- **OPERATE/STANDBY** per Knopf oder **Strg+O** (nicht während des Sendens)
- **FAN** schaltet STANDARD → CONTEST → BROADCAST, **MEffA** AUTO/OFF. Geschrieben wird wie vom PGXL Utility die
  vollständige `setup`-Gruppe (vorher `setup read`), damit nur der geänderte Wert wechselt.
- Balken für Leistung (aus `fwd` in dBm), SWR (aus der Rückflussdämpfung `swr`), Drainstrom, PA- und HL-Temperatur; Vdd, Vac, Bias A/B
- Abfrage `status` alle 250 ms, beim Senden alle 100 ms. Ein Autorisierungscode wird nur gesendet, wenn der PGXL ihn verlangt.

Das Band lässt sich über diese Schnittstelle nicht vorgeben – der PGXL bestimmt es weiterhin selbst (z. B. RF-Sense).

## Flex-Emulation (Beta, Schritt 1) – neu in 0.1.5
K3 Control kündigt sich im LAN als FlexRadio an (UDP-Discovery auf Port 4992) und nimmt Verbindungen auf TCP 4992 an.
Der K3 erscheint als **Slice 0** auf ANT1 (bei SPLIT zusätzlich Slice 1 als TX), Senden als Interlock-Zustand `TRANSMITTING`.
`amplifier create`, `meter create` und `interlock create` bekommen Handles; alle anderen Befehle werden mit OK beantwortet.

**Alles, was ein Client schickt, wird mitgeschnitten:** `%AppData%\K3Control\flexemu_<Datum>.log` (und Monitor im Setup).

1. Setup → Reiter **Flex-Emulation**: aktivieren, Name/Seriennummer/Modell (Standard: K3-Control, 1234-5678-K3C0-0001, FLEX-6600), Netzwerkkarte.
2. Windows-Firewall: TCP und UDP 4992 für „Private Netzwerke“ erlauben.
3. PGXL Utility: für **Port A** die Bandquelle **Flex** wählen und das Radio „K3-Control“ zuordnen.
4. Statusleiste „● Flex-Emu (n)“ zeigt verbundene Clients.

Hinweise: SmartSDR auf anderen PCs sieht ein zusätzliches Radio „K3-Control“ – nicht damit verbinden.
Der K3 kann über die Emulation nicht am Senden gehindert werden; die Hardware-PTT zum PGXL bleibt Pflicht.

## Versionen
0.1.1 FlexControl · 0.1.2 Panadapter · 0.1.3 Antenna Genius · 0.1.4 Power Genius XL · 0.1.5 Flex-Emulation (Schritt 1) · 0.1.6 Emulation läuft bei offenem Setup weiter · 0.1.7 virtueller SmartSDR-Client, vollständiger Slice-Status · 0.1.8 Module nebeneinander · 0.1.9 Panadapter links/rechts/oben/unten, ohne VFO-Strich im Wasserfall · 0.1.10 Funktionsleiste, TX-Metering · 0.1.11 Audio-Engine + GhostLink-Server · 0.1.12 Webserver (Fernbedienung im Browser) · 0.1.13 Audio, PTT und CW im Browser · 0.2.0 Flex-Emulation für Bedien-Clients (AetherSDR), Stufe 1

## Extra
Statt eines COM-Ports kann auch für den K3 `tcp:host:port` eingetragen werden (z. B. ser2net auf einem Raspberry Pi am K3).

## Einstellungen
`%AppData%\K3Control\settings.ini`

## Selbst bauen
Unter Windows `build.cmd` ausführen (nutzt `csc.exe` aus dem .NET Framework, kein Visual Studio nötig).

## Lizenz
ML-Control steht unter der GNU General Public License v3 (`LICENSE`). Verwendete Fremdkomponenten und deren Lizenzen: `THIRD-PARTY-NOTICES.md` (u. a. 7-/14-Segment-Schrift DSEG © keshikan, SIL Open Font License 1.1).

## 0.4.0 (Beta)
- Sprachauswahl Deutsch/Englisch: Ansicht → Language/Sprache oder Setup → K3. Umschaltung sofort ohne Neustart (Menüs, Panel, Statusleiste; Dialoge beim nächsten Öffnen). Neuinstallationen starten auf Englisch, bestehende Installationen bleiben auf Deutsch. Die Browser-Fernbedienung folgt der Einstellung.
- Installationsprogramm `K3Control_Setup_0.4.0.exe` (Startmenü, optional Desktop-Verknüpfung und Firewall-Freigabe, Deinstallation über „Apps“).

## 0.3.1 (Beta)
- Flex-Emulation: CW-Tempo aus dem Client (`cw wpm`) wird an K3 (KS) und WinKey übernommen und gespeichert – vorher sprang es auf 28 zurück. `cw break_in` schaltet QSK am K3.
- K3-Tempo (KS) wird laufend abgefragt, damit Änderungen am K3 auch im Client erscheinen.

## 0.3.0 (Beta)
Senden über Flex-Bedien-Clients (Maestro, AetherSDR):
- **PTT** (`xmit 1/0`) über die gemeinsame PTT-Steuerung (Reiter „Fernbetrieb“: CAT/RTS/DTR). Nur ein Sender gleichzeitig – Browser-Fernbetrieb und Flex-Client sperren sich gegenseitig.
- **Mikrofon**: remote_audio_tx (Opus oder unkomprimiert, UDP-Port 4991) → Audio-Ausgabe zum K3; Mikrofon-Pegel (MICPEAK/MIC) im Client.
- **TUNE** (`transmit tune 1/0`) mit der Tune-Leistung des Clients; danach wird die vorige Leistung wiederhergestellt.
- **CW mit Taste/Paddle**: `cw key`/`cw ptt` über TCP und netcw-UDP (Mehrfachkopien werden über die laufende Nummer aussortiert). Wiedergabe nach den Zeitstempeln des Clients mit fester Verzögerung (Setup → Flex → CW-Tastung, Standard 50 ms) auf DTR oder RTS eines eigenen COM-Ports.
- Sicherungen: Rückfall auf Empfang bei Trennung, nach 3 s ohne Ping und nach der maximalen Sendezeit; Taste nach 5 s Dauerdruck automatisch los. Alle Sende-Ereignisse stehen mit Grund im flexemu-Log.

## 0.2.10 (Beta)
- Flex-Emulation: Slice B = VFO B des K3. Im Client angelegte Slice B bleibt bestehen (vorher sofort wieder „in_use=0“), lässt sich abstimmen, per Klick einstellen (wenn aktiv) und mit „TX“ auf Slice B wird SPLIT eingeschaltet. Entfernen von Slice B schaltet SPLIT aus.

## 0.2.9 (Beta)
- Flex-Emulation: Klicken/Tippen in Panadapter oder Wasserfall des Clients (`slice m <MHz> pan=…`) stimmt den K3 ab.

## 0.2.8 (Beta)
- Flex-Emulation: Bei Abstimmung durch den Client (slice tune … autopan=0) schiebt der Client den Ausschnitt selbst nach (display pan set center=…), die Emulation greift nicht mehr ein. Nur bei Frequenzänderungen am K3 selbst springt die Mitte nach.
- Geänderte Panadapter-Mitte wird sofort und vor den ersten Daten der neuen Lage gemeldet, doppelte Statusmeldungen entfallen.

## 0.2.7 (Beta)
- Flex-Emulation: Die Panadapter-Mitte für Flex-Clients bleibt beim Drehen stehen (wie beim echten Radio, autopan=0) und springt erst nach, wenn der VFO den Ausschnitt verlässt. Vorher wanderte die Mitte bei jedem Schritt mit – Maestro baute dabei jedes Mal den Wasserfall neu auf (weißes Aufblitzen).
- Verschieben des Panadapters im Client verschiebt nur den Ausschnitt, nicht mehr den VFO.

## 0.2.6 (Beta)
- Flex-Emulation: eigene Spanne für Flex-Clients (FxPanSpan) – Zoomen in AetherSDR/Maestro ändert den Panadapter von K3 Control nicht mehr. Der RTL-Datenstrom wird dafür in zwei unabhängigen Ausschnitten verarbeitet.
- Lautstärkeregler des Clients (audio_level) regelt das Remote-Audio (50 = unverändert, 100 = +12 dB, 0 = stumm) statt der K3-Lautstärke.
- Wasserfall: Auto-Black geglättet; nach dem Umstimmen des RTL-SDR werden alte Abtastwerte verworfen (weißes Aufblitzen beim Drehen).

## 0.2.5 (Beta)
- Panadapter: Beim Drehen am VFO wird der gemittelte Spektrumverlauf mitgeschoben statt bei jedem Schritt neu begonnen. Vorher zeigte die Kurve während des Drehens nur ungemittelte Einzelspektren (starkes Zittern, besonders bei schmaler Spanne).

## 0.2.4 (Beta)
- Flex-Emulation: Audiopakete tragen jetzt einen fortlaufenden VITA-Zeitstempel (Sample-Zähler). Maestro/FlexLib sortieren Opus nach Zeitstempel und haben bisher alle Pakete einer Sekunde bis auf eines als Duplikat verworfen („Plopp“ einmal pro Sekunde).

## 0.2.3 (Beta)
- Flex-Emulation: RX-Audio auch unkomprimiert (float32 stereo 24 kHz, PCC 0x03E3), wenn der Client `compression=none` anfordert – so wie Maestro/SmartSDR im LAN. Vorher kam immer Opus an (nur „Plopp“ bei Maestro).
- Wasserfall: Auto-Black-Pegel (Rauschboden) wird mitgeschickt; vorher 0 → Maestro zeigte alles weiß.
- VITA-Paketzähler je Stream statt je Pakettyp.

## 0.2.2 (Beta)
- Flex-Emulation: Seriennummer im echten Flex-Format (nur Ziffern, 4×4, dritter Block = Modell), da Maestro „invalid serial number“ meldet. Alte Nummern werden automatisch ersetzt (Standard 2450-1213-6600-0301).
- `info` meldet die tatsächlich verwendete Version (vorher „auto“).

## 0.2.1 (Beta)
- Flex-Emulation: Bandwahl aus AetherSDR/Maestro (`display pan set … band=40`) schaltet den K3 per BN um.
- CWX: Text aus dem Client wird über den WinKey gesendet (falls COM-Port eingestellt), sonst über den K3-Keyer (KY). WPM und Abbrechen werden übernommen.
- Panadapter-RF-Gain des Clients: −8 = ATT, 0 = aus, +8 und mehr = PRE.
- Pan-Größe `xpixels/ypixels` (AetherSDR-Schreibweise) wird erkannt.
