# Planar WallDirector VC v1.0

Part of **[Crestron Modules](https://github.com/Prophet6/Crestron-Modules)**.

RS-232 and TCP control for a Planar **WallDirector** video controller. The command set is taken from Planar manual **020-1332-00I**, *RPS and Video Controller RS232 User Guide*. That manual covers every Planar video controller. This module has not been tried on a live controller. It stays in this folder until that test is done.

This project is not affiliated with Crestron Electronics or Planar.

<img src="Screenshot%202026-11-19%20175145.png" alt="Planar WallDirector VC symbol" width="400">

| File | Role |
|------|------|
| `Planar WallDirector VC v1.0.usp` | SIMPL+ symbol. Press F1 on the symbol for the pin and command notes. |

## Models

The current WallDirector VC line uses this command set. Each model has four HDMI inputs. Power, brightness, and presets are the same on each model.

| Model | DisplayPort |
|-------|-------------|
| VC4H-BP+ | Yes. `DisplayPort` sends `QCONFIG=VCn.DP`. |
| VC4-L F | Yes. `DisplayPort` sends `QCONFIG=VCn.DP`. |
| VC9H-BP+ | Yes. `DisplayPort` sends `QCONFIG=VCn.DP`. |
| VC4-HSL | High Speed Link. A `DisplayPort` press is rejected. |
| VC4-L-F10G | High Speed Link. A `DisplayPort` press is rejected. |
| VC8-L-C5G | High Speed Link. A `DisplayPort` press is rejected. |

## Connection

Wire `To_Device` and `From_Device` to a Crestron COM port, or to a **TCP/IP Client**.

| Path | Settings |
|------|----------|
| RS-232 | 19200 baud, 8 data bits, no parity, 1 stop bit, no flow control |
| TCP or UDP | Port **57**. Turn the port on under WallDirector Security Settings first. The socket is raw TCP, not Telnet. |

The manual's example address is `192.168.0.12`. A live system may use another address. The controller front panel shows the address in use.

The video controller RS-232 jack is RJ45, not DB9.

| Crestron COM | Planar RJ45 |
|--------------|-------------|
| Pin 2 (Rx) | Pin 3 (Tx) |
| Pin 3 (Tx) | Pin 6 (Rx) |
| Pin 5 (ground) | Pin 4 or pin 5 |

## What it sends

| Control | Command |
|---------|---------|
| Power on / off | `SYSTEM.POWER=ON` / `SYSTEM.POWER=OFF` |
| Brightness 0–100 | `WALL.BRIGHTNESS=n`, or `WALL.BRIGHTNESS+` / `WALL.BRIGHTNESS-` |
| HDMI 1–4 | `QCONFIG=VC1.IN1` through `VC1.IN4` |
| DisplayPort | `QCONFIG=VC1.DP` on a model that has a DisplayPort input |
| Preset 1–8, or `Preset_Slot` 1–999 | `PRESET.RECALL(n)` |
| Save the current layout | `PRESET.SAVE(n)` using `Preset_Slot` |
| Any other protocol line | `Direct_Command`, without a carriage return |

`Controller` selects the video-controller number in `QCONFIG`. The default is `1`, which produces `VC1`.

`Poll_Enable` asks for power, brightness, the active preset, and the Big Picture source, one query each `Poll_Interval` (default 2 seconds). Replies use a colon, for example `SYSTEM.POWER:ON`. `Last_Response` shows the last line received.

`Power_Off_FB` starts high. It stays high until a `SYSTEM.POWER` reply. A power press does not change feedback by itself.

`Preset_Active_FB` is `0` when the wall reports that no preset is active. Slots 1 through 8 also light `Preset_1_FB` through `Preset_8_FB`. `Preset_Name` is filled from `PRESET.NAME` when the active slot changes.

## Not in this version

Zone geometry (`ZONE.INPUT`, `ZONE.RECT`, and the rest of the windowing set), per-panel `PANEL.POWER`, and network setup are not wrapped. `Direct_Command` can send those lines during a test.

The older Planar Z6 module and the Clarity Matrix module use different protocols. They do not drive a WallDirector video controller.
