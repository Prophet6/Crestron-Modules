# Colorlight Z5 v1.0

Part of **[Crestron Modules](https://github.com/Prophet6/Crestron-Modules)**.

V-Protocol control for a Colorlight **Z5** video processor. The frames come from the public Bitfocus Companion module `companion-module-colorlight-processor` (V-Protocol commands for black, freeze, test, brightness, preset, layer signal, and a raw hex command). This module has not been tried on a live processor. It stays in this folder until that test is done.

This project is not affiliated with Crestron Electronics or Colorlight.

| File | Role |
|------|------|
| `Colorlight Z5 v1.0.usp` | SIMPL+ symbol. Press F1 on the symbol for the pin and command notes. |

## Connection

Wire `To_Device` and `From_Device` to a **TCP/IP Client**, or to a Crestron COM port. The module does not open the socket.

| Path | Settings |
|------|----------|
| TCP | Port **9999**. Colorlight's usual address is `192.168.1.10`. |
| RS-232 | 115200 baud, 8 data bits, no parity, 1 stop bit. Colorlight lists this for third parties. The frames below were published for TCP. |

Turn `Heartbeat_Enable` on for a TCP connection. Every `Heartbeat_Interval` (default 1.5 seconds) the module sends `99 99 00 08 00 00 00 00` so an idle socket is not dropped. The heartbeat has no device index.

`Device_ID` is 1 to 64. The frame carries that number minus 1 as a little-endian 16-bit value. Device 1 sends `00 00`. `Broadcast` high sends `FF FF`.

## What it sends

| Control | Frame |
|---------|--------|
| Black on / off | 18 bytes, first byte `10`. Last byte is 1 or 0. |
| Freeze on / off | Same tail, first byte `11`. |
| Test mode 0–14 | Same tail, first byte `12`. Last byte is the mode. |
| Brightness 0–100 | 19 bytes, first byte `50`. The value is percent times 100, little-endian. 50% is `88 13`. |
| Preset 1–16 | 19 bytes, header `07 10 03 13`. The slot is sent minus 1. |
| HDMI, DisplayPort, 12G-SDI | Three frames: the layer action, then `52 00 10 ...`, then `50 00 10 ...`. |
| Any other packet | `Hex_Command`, an even number of hex digits. Spaces are ignored. |

`Preset_1` through `Preset_8` are presses. `Preset_Slot` covers 1 through 16. Slots 9 through 16 light `Preset_Active_FB` only.

`Test_Off` through `Test_White` are modes 0 through 4. `Test_Mode` also reaches modes 5 through 14 (moving lines, gradients, and test-pattern black). Test-pattern black is not the black-screen command.

Replies are discarded. `Last_Command` and the feedback outputs remember the last command this module sent. `Black_Off_FB`, `Freeze_Off_FB`, and `Test_Off_FB` start high. That is the assumed picture, not a report from the processor. The analog inputs are stored at startup and are not sent until they change.

## Source buttons

Companion's V-Protocol layer map does not list the Z5. HDMI, DisplayPort, and SDI use the marks shared by the other V-Protocol processors in that map:

| Button | Interface type | Interface id |
|--------|----------------|---------------|
| 12G-SDI | `22` | `00` |
| HDMI 2.0 | `20` | `01` |
| DisplayPort | `21` | `02` |

Board id is `10 00` and board type is `18` on all three. The command does not carry a window number. The Z5 DisplayPort connector is DP 1.2. Treat these three buttons as untested on a Z5.

## Not in this version

Window size and position, picking window 1, 2, or 3, cabinet mapping, calibration, color adjustment, and Art-Net are not wrapped. `Hex_Command` can send a captured packet during a test.

The older Z-Protocol (X-series senders) and the PepperDash Colorlight Z6 plugin are different frames. They do not belong on this symbol.
