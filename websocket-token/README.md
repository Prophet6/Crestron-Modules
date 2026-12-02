# WebSocket Token Manager v1.3

Part of **[Crestron Modules](https://github.com/Prophet6/Crestron-Modules)**.

Crestron SIMPL+ / Simpl# helper for the processor WebSocket authentication token and User Page Authentication. The symbol opens SSH to `127.0.0.1` with the admin parameters and runs `websockettoken` and `userpageauth`. It also builds the HTML5 URL that carries the token.

**Unfinished.** Pulse the digital inputs one at a time, with a delay between pulses. Overlapping commands are not queued yet.

The checked-in `Websocket Token Manager.clz` was packaged with `Include4.dat` (SIMPL# plugin, 2/13/2026). Treat it as **4-Series**. Source is Visual Studio 2008 / .NET CF 3.5. A 3-Series image needs a rebuild in Visual Studio 2008 with the Crestron Simpl# plugin.

This project is not affiliated with Crestron Electronics.

## Files

| File | Role |
|------|------|
| `WebSocket Manager v1.3.usp` | SIMPL+ symbol. Database name is **WebSocket Token Manager v1.3**. |
| `Websocket Token Manager.clz` | Compiled Simpl# library. Keep it next to the `.usp`. |
| `Websocket Token Manager/` | Simpl# source (Visual Studio 2008) |

## Load

1. Keep `Websocket Token Manager.clz` in this folder.
2. Compile SIMPL+ for 4-Series:

   ```powershell
   & "C:\Program Files (x86)\Crestron\Simpl\SPlusCC.exe" `
     \rebuild "WebSocket Manager v1.3.usp" `
     \target series4
   ```

3. `.usp` files must be **CRLF**. LF-only is Error 1700.

After editing `Websocket Token v1.3.cs`, rebuild in Visual Studio 2008 and copy `Websocket Token Manager.clz` here.

## Signals

| Input | Role |
|-------|------|
| Initialize | Read the current token and User Page Authentication state |
| User_Page_Auth_On / User_Page_Auth_Off | Turn User Page Authentication on or off |
| Retrieve_Token | Read the current token |
| Generate_Token | Create a new token |
| Delete_Token | Remove the current token |
| Generate_URL | Build `URL$` from the token, processor IP, `Project_Name$`, and `IPID$` |
| Project_Name$ | Web project folder name |
| IPID$ | Optional hex IP ID for the URL query string |

| Output | Role |
|--------|------|
| No_Auth_Token_FB | High when no token is present |
| Truncation_Alert_FB | High when the URL would pass 255 characters |
| User_Page_Auth_FB | High when User Page Authentication is on |
| Current_Token$ | Current WebSocket token |
| URL$ | `https://<ip>/<project>/index.html` with the token, and `ipID` when `IPID$` is set |

| Parameter | Default |
|-----------|---------|
| AdminUsername$ | `admin` |
| AdminPassword$ | blank |

## Version history

| Version | Date | Changes |
|---------|------|---------|
| v1.0 | 12/02/2026 | Token read, generate, and delete through `CrestronConsole.SendControlSystemCommand`. |
| v1.1 | 02/12/2026 | Admin credentials on the Simpl# type. SSH is used for the elevated console commands. |
| v1.2 | 02/13/2026 | User Page Authentication on, off, and feedback. |
| v1.3 | 02/13/2026 | HTML5 URL from the token, processor IP, project name, and optional IP ID. |
