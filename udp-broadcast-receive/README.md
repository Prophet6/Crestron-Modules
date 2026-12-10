# UDP Broadcast and Receive

Part of **[Crestron Modules](https://github.com/Prophet6/Crestron-Modules)**.

Crestron UDP modules for **4-Series** processors. Two things live in this folder:

1. A **room system**: one master processor polls the room processors, keeps a list of them, broadcasts a fire alarm, and sends power and preset commands.
2. The **beacon** modules: a broadcast `MAC,UID,Data` packet and a latch that follows one peer.

This project is not affiliated with Crestron Electronics.

## Files

| File | Role |
|------|------|
| `UDP Room Server v1.0.umc` | User module for the master processor. Polls, lists up to 64 rooms, sends the fire alarm and the commands |
| `UDP Room Client v1.0.umc` | User module for each room processor. Answers the poll, listens for fire alarm and commands |
| `UDP Census Server v1.0.usp` | Polls and keeps up to 64 clients |
| `UDP Census Client v1.0.usp` | Answers `?POLL`. Keeps no list |
| `UdpCensusServer_v1.clz`, `UdpCensusClient_v1.clz` | Simpl# libraries for the two census symbols. Keep each one next to its `.usp` |
| `UDP Room Command v1.0.usp` | Turns a power or preset press into one packet |
| `UDP Room Fire v1.0.usp` | Turns the alarm contact into `ALARM` or `NORMAL` and repeats it |
| `UDP Room Name v1.0.usp` | Picks the room name: the override if it is not empty, otherwise the parameter |
| `UDP Broadcast and Receive v2.1.usp` | Beacon with a `Destination` pin. Empty broadcasts, a valid IPv4 unicasts |
| `UDP Broadcast and Receive v2.0.usp` | Beacon. Broadcast `MAC,UID,Data` on a timer. Reply is off unless a new sender must be answered once |
| `UDP Extract Data v2.0.usp` | Latch one peer on IP / MAC / UID and drop it after `Timeout` of silence |
| `*.html` | The F1 help page for each symbol. Leave each one next to its module |
| `Testing UDP Stuff.smw` | Test program with one server and one client |

The old `UDP Census v1.0` (one symbol, two modes) is replaced by the separate Census Client and Census Server. The older beacon and latch versions are kept locally in `_archive` and are not in the repo.

---

## Room system

Put **UDP Room Server** on the master. Put **UDP Room Client** on each room. Both are 4-Series only. The program also needs the symbols each one uses: the client needs UDP Census Client v1.0, UDP Broadcast and Receive v2.0 and UDP Extract Data v2.0. The server needs UDP Census Server v1.0, UDP Broadcast and Receive v2.1, UDP Room Command v1.0 and High-Low State.

Three UDP ports are used:

| Port | Job | Packet |
|------|-----|--------|
| 50001 | Census | Master broadcasts `?POLL`. Each room answers the master with `!HERE,MAC,UID,Data` |
| 50002 | Fire alarm | Master broadcasts `MAC,FIRE,ALARM` or `MAC,FIRE,NORMAL` |
| 50003 | System commands | Master sends `MAC,POWER,ON`, `MAC,POWER,OFF` or `MAC,PRESET,n` |

### UDP Room Client

Hold **Enable** high when the room should be on the network. **Enable_FB** follows it. Set these:

| Connect | Use |
|---------|-----|
| `Processor_MAC` | The processor LAN MAC, 17 characters with colons. It is the MAC in the census reply |
| `Processor_Hostname` | The processor hostname. It is the `Data` field in the reply. No commas |
| `Room Name` (parameter) | The room's census name. No spaces and no commas. Two rooms with one name become one row on the master |
| `Room_Name` (optional input) | Use when the name has to come from logic. It replaces the parameter |

Drive the room from the outputs:

- `System_Power_On` and `System_Power_Off` pulse for 0.1 s.
- `System_Preset_1` through `System_Preset_6` pulse for 0.1 s each.
- `Fire_Alarm_Active` and `Fire_Alarm_Normal` are levels.
- The `*_Online_FB`, `*_Server_IP`, `*_Server_MAC` and `*_Server_Data` outputs show which sockets are open and who last sent.

A fire alarm drops after 300 seconds with no `FIRE` packet, or when Enable goes low. The server repeats `ALARM` every 60 seconds by default, so the alarm stays up. While Enable is low every digital output is low.

### UDP Room Server

Hold **Enable** high. Run only one master on these ports. A second master also polls and also sends the alarm and the commands.

| Connect | Use |
|---------|-----|
| `Processor_MAC` | The master LAN MAC. It is in every fire and command packet |
| `Processor_Hostname` | The master hostname. Required |
| `Master Name` (parameter) | A name for this processor. No spaces and no commas |
| `Master_Name` (optional input) | Name from logic. Replaces the parameter |
| `Fire_Alarm` | The alarm contact. High sends `ALARM` and repeats it. Low sends `NORMAL` once |
| `System_Power_On`, `System_Power_Off`, `System_Preset_1`..`6` | Pulse the command you want the rooms to run |
| `Command_Index` | `0` sends to every room. `1` to `64` sends to that row of the list, only when that room is online |
| `Poll` | Pulse to run a census now |

Parameters:

| Parameter | Default | Meaning |
|-----------|---------|---------|
| Poll Interval | 30s | Time between polls. `0s` polls only when `Poll` is pulsed |
| Poll Window | 3s | How long answers are accepted after a poll |
| Fire Repeat | 60s | How often `ALARM` is sent again while the contact is high. Keep it under 300s |
| Misses | 3 | Missed polls in a row before a room leaves the list. The `Misses` input at `0` uses the parameter |
| Sort | 3 | `1` IP, `2` MAC, `3` UID. The `Sort` input of 1, 2 or 3 replaces the parameter |

The client list has five groups of 64 signals: `Client_Online`, `Client_IP`, `Client_MAC`, `Client_UID` (the room name) and `Client_Data` (the hostname). Row 1 is the first room in the current sort. IP order is numeric. MAC and UID are character order. Changing the sort changes which room is row 1. A 65th new room pushes out the oldest. The master is not a row.

`Command_Busy_FB` is high while a command is going out. Presses that arrive then wait in a queue of 8. `Census_Polling_FB` is high during the answer window. `Census_Count` is how many of the 64 slots are filled. `Fire_State_FB` follows the contact.

### Building blocks

| Symbol | Notes |
|--------|-------|
| **UDP Census Client v1.0** | Answers `?POLL` on UDP 50001 with `!HERE,MAC,UID,Data`. The reply MAC is always 17 characters with colons, even when `Mac` is longer. A port outside 1024-65535 becomes 50001 |
| **UDP Census Server v1.0** | Polls on UDP 50001 and keeps up to 64 clients. It does not answer polls and does not list itself. Pins: `Enable`, `Poll`, `Misses_Override`, `Sort_Override`. Outputs: `Count` and the `Client_*` strings |
| **UDP Room Command v1.0** | One POWER or PRESET packet for each press. `Command_Index` 0 leaves `Destination` empty (broadcast). 1 to 64 uses that client IP when it is online. One command at a time |
| **UDP Room Fire v1.0** | Holds `ALARM` while `Alarm` is high and `NORMAL` while it is low. Pulses `Refresh` on the `Repeat` interval while the alarm is high, and once when the socket opens |
| **UDP Room Name v1.0** | `Name` is `Override` when that string is not empty, otherwise `Master_Name` |

Press **F1** on a symbol for its help page.

### Build the Simpl# libraries

The `.clz` files are in the folder. Rebuild them only when you change the C#. SPlusCC does not rebuild a `.clz`.

```powershell
& "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe" `
  "UdpCensusClient\UdpCensusClient.sln" /p:Configuration=Release /v:m
& "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe" `
  "UdpCensusServer\UdpCensusServer.sln" /p:Configuration=Release /v:m

Copy-Item "UdpCensusClient\UdpCensusClient\bin\Release\UdpCensusClient_v1.clz" .
Copy-Item "UdpCensusServer\UdpCensusServer\bin\Release\UdpCensusServer_v1.clz" .

& "C:\Program Files (x86)\Crestron\Simpl\SPlusCC.exe" `
  \rebuild "UDP Census Client v1.0.usp" \target series4
& "C:\Program Files (x86)\Crestron\Simpl\SPlusCC.exe" `
  \rebuild "UDP Census Server v1.0.usp" \target series4
```

(`UdpCensus\` is the earlier single-symbol census source. It is kept for reference.)

---

## UDP Broadcast and Receive v2.1

Same pins and behavior as v2.0, plus one input:

| Pin | Role |
|-----|------|
| Destination (input) | Empty or invalid sends to `255.255.255.255`. A valid IPv4 address sends every transmission to that address, other than `0.0.0.0` and `255.255.255.255` |

The listen socket still listens on `255.255.255.255`. UDP_Port defaults to **50002** (v2.0 changed to 50002 too).
## Beacon modules

Compile SIMPL+ for 4-Series:

```powershell
& "C:\Program Files (x86)\Crestron\Simpl\SPlusCC.exe" `
  \rebuild "UDP Broadcast and Receive v2.0.usp" `
  \target series4

& "C:\Program Files (x86)\Crestron\Simpl\SPlusCC.exe" `
  \rebuild "UDP Extract Data v2.0.usp" `
  \target series4
```

In SIMPL Windows, add **UDP Broadcast and Receive v2.0**. Add one **UDP Extract Data v2.0** for each peer this program acts on, not one per processor on the network. Set **UDP_Port** (default 50002). Hold **Enable** high. Put a real MAC on **Mac** before expecting the timed announce. On a network of hundreds of processors, set **Announce_Interval** to 15s or 30s and leave **Reply** off.

`.usp` files must be saved with **Windows (CRLF)** line endings or SIMPL+ reports Error 1700.

Use **50011 or higher** for processor-to-processor TCP. UDP 50001 is the census, 50002 the beacon and fire alarm, 50003 the room commands.

---

## v2.0 pins

```
                | UDP_Port           |
                | Enforce_Format     |
                | Announce_Interval  |
                | Reply              |
Enable          |                    | Enable_FB
Retrigger       |                    |
                |                    |
                |                    | Packet_Rx
                |                    | Received_IP
Mac             |                    | Received_MAC
UID             |                    | Received_UID
Data            |                    | Received_Data
```

| Pin / parameter | Role |
|-----------------|------|
| Enable | Latched. High opens the socket. Low closes it. If the socket drops while Enable is high, it is opened again. |
| Retrigger | Pulse to send now, even when Data is empty. |
| Mac | Local MAC. 12 hex digits, or 17 bytes with `:` or `-`. The timed announce waits until this is a real MAC. |
| UID | Local id. Letters, digits, hyphen, underscore, up to 32 bytes. |
| Data | Payload, up to 255 bytes. A change sends when Data is non-empty. |
| Enable_FB | High while the listen socket is open on `255.255.255.255`. |
| Packet_Rx | 0.05 s pulse after the four received strings are written. |
| Received_IP / MAC / UID / Data | Last accepted packet. Own packets are never written here. |
| UDP_Port | 1024–65535, default 50002. |
| Enforce_Format | `0d` No enforcement (default). `1d` Enforce MAC,UID,Data. |
| Announce_Interval | Time between announces. `0s` off. Default `5s`. Maximum `600s`. Use 15s or 30s when hundreds of processors share the port. |
| Reply | `0d` Off (default). `1d` Answer each new sender once. |

### Announce

While **Enable** is high and **Announce_Interval** is not `0s`, the module sends `MAC,UID,Data` on that period, including when Data is empty. The first announce goes out as soon as the socket is open and **Mac** is valid. **Retrigger** and a non-empty **Data** change still send immediately.

Every processor receives every announce. Two hundred processors at 5s is about 40 datagrams a second at each one, and each datagram rewrites the received strings. Fifteen or thirty seconds is the setting for that fleet. The broadcast is how peers learn each other. A unicast answer to every announce would be one packet for every pair of processors.

### Reply

**Reply** defaults to off. Turn it on only when a new sender must hear you before your next announce. The module then answers that IP once, remembers it for 60 seconds after the last packet from it, and sends at most one reply every 0.5 seconds. One hundred twenty-eight senders fit in the table. A sender past that still hears the broadcast and gets no unicast.

SIMPL+ keeps one destination on a UDP socket. For the reply, the listen socket is pointed at the sender and then put back on `255.255.255.255`. A datagram that arrives in that gap can be missed.

### Payload

Wire format, no spaces, max 306 bytes:

```text
MAC,UID,Data
00:00:00:00:00:00,123456789,[Type]value
```

No enforcement: clear the four received outputs, then fill what matched. A payload that is not a MAC or UID becomes `Received_IP` plus the whole datagram in `Received_Data`.

Enforce MAC,UID,Data: only a full packet updates the outputs. Anything else leaves the last good values in place.

Own packets are dropped. A payload equal to what this module would send, or a MAC + UID that matches this module, never updates the outputs and never gets a reply.

---

## UDP Extract Data v2.0

One instance per peer. Wire `Packet_Rx` and the four `Received_*` outputs to the same names. Do not wire `Enable_FB`.

```
Packet_Rx           | Timeout    | Online_FB
                    |            |
Match_IP_Override   | Match_IP   |
Match_MAC_Override  | Match_MAC  |
Match_UID_Override  | Match_UID  |
                    |            |
Received_IP         |            | Peer_IP
Received_MAC        |            | Peer_MAC
Received_UID        |            | Peer_UID
Received_Data       |            | Peer_Data
```

Match parameters default to `[SKIP]` (that field is not used). Any combination of IP / MAC / UID may be set. All **active** fields must match (AND). Exact, case-sensitive.

At boot, locals take the parameters, then any override with length > 0. A `CHANGE` on an override stores that string. Empty means `[SKIP]` from then on and does not fall back to the parameter.

`Packet_Rx` matches immediately, after v2.0 has finished writing the four strings. The `Received_*` change path still waits 0.01 s, so Extract v2.0 can also sit on the archived v1.3 beacon, which has no `Packet_Rx`.

A non-match does not clear a held peer. **Timeout** does. `0s` keeps the last match and leaves `Online_FB` high. Any other time (default `15s`, maximum `600s`) drops `Online_FB` and clears the peer outputs when no new match arrives.

`Peer_UID` is `Received_UID` from the matching packet. `Peer_Data` is the raw `Received_Data`.

---

## Archived v1.3

The local `_archive` folder (not in the repo) has **UDP Broadcast and Receive v1.3** and **UDP Extract Data v1.0**. v1.3 sends only on **Retrigger** or a non-empty **Data** change. It does not answer the sender. Extract v1.0 has no `Online_FB` and holds a peer until a newer match replaces it.

---

## Notes

- `#ENABLE_TRACE` is commented out. Uncomment it to print send and receive lines to the console.
- Limited broadcast (`255.255.255.255`) stays on the local subnet.

## Version History

**UDP Room Client / Room Server, Census Client / Census Server, Room Command / Fire / Name**

| Version | Date | Changes |
|---------|------|---------|
| v1.0 | 2026-12-08 | First release of the room system. Census split into a Client (answer only) and a Server (poll, 64-client list, miss count, sort). Room Name added 2026-12-09. Census Client `Mac` accepts a longer serial 2026-12-10. Replaces UDP Census v1.0. |
**UDP Broadcast and Receive**

| Version | Date | Changes |
|---------|------|---------|
| v2.1 | 2026-12-08 | `Destination` input: a valid IPv4 unicasts every transmission, empty or invalid broadcasts. |
| v2.0 | 2026-10-19 | (2026-12-08: UDP_Port default 50002.) `Announce_Interval` (default 5s, `0s` off). **Reply** off by default; on answers each new sender once, at most every 0.5 s, and forgets an IP after 60 s of silence. `Packet_Rx` after the received strings are written. 4-Series. |
| v1.3 | 2026-09-09 | Latched `Enable` / `Enable_FB`. `Retrigger`. `Enforce_Format`. Receive clears then fills. Always ignores own broadcasts. |
| v1.2 | | Broadcast `MAC,UID,Data` and parse incoming UDP on a configurable port |

**UDP Extract Data**

| Version | Date | Changes |
|---------|------|---------|
| v2.0 | 2026-10-18 | `Packet_Rx` matches immediately. `Online_FB` and `Timeout` (default 15s, `0s` keeps the last match). |
| v1.0 | 2026-09-09 | Initial companion latch / filter |
