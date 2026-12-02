# Poly REST API v1.0

> [!WARNING]
> **Teams and Zoom call status is not available on Poly VideoOS 5.1.0.**
> A Studio G62 on firmware 5.1.0 does not report Teams or Zoom call status. `In_Meeting_FB` will not track those meetings. Audio level, mute, and basic system info still come back.
> The next Poly firmware is expected to add Teams and Zoom API support. As of 25 November 2026 there is no release date and no list of what those calls will be.

Part of **[Crestron Modules](https://github.com/Prophet6/Crestron-Modules)**.

**4-Series only.** Tried on a live Studio G62 running VideoOS 5.1.0. Recompile the SIMPL Windows program after updating this library. The archive must not contain `SimplSharpHelperInterface.dll`. That compiler DLL in the program directory wedges a 4-Series processor, and the missing `.sig` error afterwards is the crash, not the cause.

This is the Poly VideoOS **REST** API (`https://<codec>/rest/...`). It is not the older command API (`button`, `notify`, `vcbutton`, `hangup`).

| File | Role |
|------|------|
| `Poly REST API v1.0.usp` | SIMPL+ symbol. Press F1 for `Poly REST API v1.0.html`. |
| `PolyRest_v1.clz` | Compiled Simpl# library. Keep it next to the `.usp`. |
| `Poly REST API/` | Simpl# source |

This project is not affiliated with Crestron Electronics or HP Poly.

<img src="Screenshot%202026-11-25%20125319.png" alt="Poly REST API symbol" width="400">

## What it does

`Connect` high logs in with `POST /rest/session` and polls until `Connect` goes low. `Query` reads status once. `Send` issues one REST call: method, path, and JSON body.

Login uses the local admin account. A non-empty serial override replaces the matching parameter. `Port_Override` and `Poll_Interval_Override` use `0` to keep the parameter. `Poll_Interval_Override` is whole seconds.

The codec certificate is self-signed. `Allow_Insecure` defaults to allow that. Leave `Allow_Insecure_Override` unwired. After that digital changes, it stays in charge. A digital already high at startup is in charge. A jammed `0` forces certificate checks.

VideoOS 4.6.2 and 5.1 require an `X-XSRF-TOKEN` header on POST, PUT, DELETE, and PATCH. The module keeps `session_id` and `XSRF-TOKEN` from the login response and sends them. A 401 or 403 logs in once and retries that call.

## Teams in-meeting

The Poly VideoOS REST reference (G62 included) does not publish a field named `inMeeting`. While `Connect` is high the default poll is:

| Read | Why |
|------|-----|
| `GET /rest/conferences` | Poly call list. `isActive` true, or a connection state of `CONNECTED`, `CONNECTING`, `RINGING`, or `INCALL`, sets `In_Meeting_FB`. |
| `GET /rest/system` | Device `state`. `READY` and `ASLEEP` are idle. `INCALL`, `INMEETING`, and `IN_A_CALL` set `In_Meeting_FB`. |
| `GET /rest/audio` | `Muted_FB` and `Volume_FB`. A failure here does not set `Fail_FB`. |

If a body contains `"inMeeting": true`, that also sets `In_Meeting_FB`. `Call_State` comes from the conference list (`IDLE` when nothing is connected). `System_State` comes from `/rest/system`.

`Status_Source` can limit the poll to conferences, system, or `Status_Path` alone. On VideoOS 5.1.0, `GET /rest/conferences` returns 404, and a Teams or Zoom meeting does not raise `In_Meeting_FB`. Partner-mode calls are not a documented REST resource.

## Generic command

`Http_Method` is `GET`, `POST`, `PUT`, `DELETE`, `PATCH`, or `HEAD`. `Command_Path` defaults to `/rest/system`. `Body` is the JSON body for `Send`. Empty method or path overrides use the parameters.

`Response_1` through `Response_8` hold the last body, 255 characters each, in order. Longer bodies are cut. `Response_Code` is the HTTP status. `Response_Ready` pulses after `Query` or `Send`. The repeating poll updates the outputs without that pulse.

`Status` is a short line such as `Not in meeting. System READY. Call IDLE. Unmuted 40`. The password is not copied there.

`Debug` high prints each HTTPS step on the processor text console. The password and session token are left out. Drive it high, then pulse `Connect` again. The lines start with `Poly REST:`.
