using System;
using System.Collections.Generic;
using System.Text;
using Crestron.SimplSharp;
using Crestron.SimplSharp.Net.Https;

namespace PolyRestLib
{
    public delegate void PolyStateHandler(
        ushort connected,
        ushort authenticated,
        ushort inMeeting,
        ushort muted,
        ushort busy,
        ushort fail,
        ushort responseReady,
        ushort volume,
        ushort httpCode);

    public class PolyRest
    {
        private const int HttpTimeoutSeconds = 10;
        private const int MaxBodyChars = 65536;
        private const int PartChars = 255;
        private const int PartCount = 8;
        private const int DefaultPollSeconds = 5;

        private static readonly object InstanceLock = new object();
        private static PolyRest _instance;

        private readonly object _sync = new object();
        private CTimer _pollTimer;
        private CTimer _workA;
        private CTimer _workB;
        private int _busySide;
        private readonly Dictionary<string, string> _cookies = new Dictionary<string, string>();
        private readonly string[] _part = new string[PartCount];
        private PolyStateHandler _handlers;

        private bool _stopping;
        private bool _busy;
        private bool _debug;
        private bool _wantConnect;
        private bool _authed;
        private bool _connectReq;
        private bool _disconnectReq;
        private bool _sendReq;
        private bool _queryReq;
        private bool _userPulse;
        private bool _fail;
        private bool _inMeeting;
        private bool _muted;
        private bool _cookieHeaderBroken;
        private bool _insecure = true;
        private int _port = 443;
        private int _pollSeconds = DefaultPollSeconds;
        private int _source;
        private int _volume;
        private int _httpCode;
        private string _ip = "";
        private string _user = "";
        private string _password = "";
        private string _method = "GET";
        private string _path = "/rest/system";
        private string _body = "";
        private string _statusPath = "/rest/conferences";
        private string _status = "Idle";
        private string _systemState = "";
        private string _callState = "IDLE";
        private bool _published;
        private ushort _pConnected;
        private ushort _pAuthenticated;
        private ushort _pInMeeting;
        private ushort _pMuted;
        private ushort _pFail;
        private ushort _pVolume;
        private ushort _pCode;
        private string _pStatus = "";
        private string _pSystem = "";
        private string _pCall = "";
        private readonly string[] _pPart = new string[PartCount];

        public PolyRest()
        {
            lock (InstanceLock)
            {
                if (_instance == null)
                    _instance = this;
            }
            for (int i = 0; i < PartCount; i++)
            {
                _part[i] = "";
                _pPart[i] = "";
            }
            CrestronEnvironment.ProgramStatusEventHandler += OnProgramStatus;
        }

        public static PolyRest Instance
        {
            get { return _instance; }
        }

        public PolyStateHandler OnState
        {
            get { return null; }
            set
            {
                if (value != null)
                    _handlers = (PolyStateHandler)Delegate.Combine(_handlers, value);
            }
        }

        public void SetTarget(string ip, ushort port, string user, string password, ushort insecure)
        {
            bool changed = false;
            lock (_sync)
            {
                string nextIp = (ip ?? "").Trim();
                string nextUser = user ?? "";
                string nextPassword = password ?? "";
                int nextPort = port;
                if (nextPort < 1)
                    nextPort = 443;
                bool nextInsecure = insecure != 0;
                changed = nextIp != _ip || nextPort != _port || nextUser != _user
                    || nextPassword != _password || nextInsecure != _insecure;
                _ip = nextIp;
                _port = nextPort;
                _user = nextUser;
                _password = nextPassword;
                _insecure = nextInsecure;
                if (changed && _wantConnect)
                {
                    _authed = false;
                    _connectReq = true;
                }
            }
            if (changed && _connectReq)
                QueueWork();
        }

        public void SetPoll(ushort intervalSeconds, ushort source, string statusPath)
        {
            lock (_sync)
            {
                int seconds = intervalSeconds;
                if (seconds < 2)
                    seconds = 2;
                if (seconds > 120)
                    seconds = 120;
                _pollSeconds = seconds;
                int src = source;
                if (src < 0 || src > 3)
                    src = 0;
                _source = src;
                string path = (statusPath ?? "").Trim();
                if (path.Length == 0)
                    path = "/rest/conferences";
                _statusPath = path;
            }
            ArmPoll();
        }

        public void SetCommand(string method, string path, string body)
        {
            lock (_sync)
            {
                string nextMethod = (method ?? "").Trim();
                if (nextMethod.Length == 0)
                    nextMethod = "GET";
                _method = nextMethod;
                string nextPath = (path ?? "").Trim();
                if (nextPath.Length == 0)
                    nextPath = "/rest/system";
                _path = nextPath;
                _body = body ?? "";
            }
        }

        public void SetDebug(ushort enable)
        {
            bool on = enable != 0;
            lock (_sync)
            {
                if (on == _debug)
                    return;
                _debug = on;
            }
            if (on)
                ConsoleLine("Debug on");
            else
                CrestronConsole.PrintLine("Poly REST: Debug off");
        }

        public void Connect()
        {
            string ip;
            string user;
            int port;
            int passwordLen;
            bool insecure;
            lock (_sync)
            {
                _wantConnect = true;
                _disconnectReq = false;
                _connectReq = true;
                _authed = false;
                ip = _ip;
                user = _user;
                port = _port;
                passwordLen = _password == null ? 0 : _password.Length;
                insecure = _insecure;
            }
            ConsoleLine("Connect " + ip + ":" + port.ToString()
                + " user " + user
                + " passwordLen " + passwordLen.ToString()
                + " tls " + (insecure ? "allow-self-signed" : "verify"));
            ArmPoll();
            QueueWork();
        }

        public void Disconnect()
        {
            lock (_sync)
            {
                _wantConnect = false;
                _connectReq = false;
                _disconnectReq = true;
                _queryReq = false;
                _sendReq = false;
            }
            ConsoleLine("Disconnect");
            StopPoll();
            QueueWork();
        }

        public void Query()
        {
            lock (_sync)
            {
                _queryReq = true;
                _userPulse = true;
            }
            QueueWork();
        }

        public void Send()
        {
            lock (_sync)
            {
                _sendReq = true;
                _userPulse = true;
            }
            QueueWork();
        }

        public void Publish()
        {
            Raise(false);
        }

        public string StatusText()
        {
            lock (_sync)
                return _status ?? "";
        }

        public string SystemStateText()
        {
            lock (_sync)
                return _systemState ?? "";
        }

        public string CallStateText()
        {
            lock (_sync)
                return _callState ?? "";
        }

        public string ResponsePart(ushort index)
        {
            int i = index;
            lock (_sync)
            {
                if (i < 1 || i > PartCount)
                    return "";
                return _part[i - 1] ?? "";
            }
        }

        private void OnProgramStatus(eProgramStatusEventType type)
        {
            if (type != eProgramStatusEventType.Stopping)
                return;
            lock (_sync)
            {
                _stopping = true;
                _wantConnect = false;
            }
            StopPoll();
            StopTimer(_workA);
            StopTimer(_workB);
        }

        private static void StopTimer(CTimer timer)
        {
            if (timer == null)
                return;
            try { timer.Stop(); }
            catch (Exception ex) { ErrorLog.Error("Poly REST: stop timer {0}", ex.Message); }
        }

        private void OnPoll(object state)
        {
            lock (_sync)
            {
                if (_stopping || !_wantConnect)
                    return;
                _queryReq = true;
            }
            QueueWork();
        }

        private void OnWorkA(object state)
        {
            RunWork(1, _workB);
        }

        private void OnWorkB(object state)
        {
            RunWork(2, _workA);
        }

        private void RunWork(int side, CTimer next)
        {
            lock (_sync)
            {
                if (_stopping)
                {
                    _busySide = 0;
                    _busy = false;
                    return;
                }
                _busySide = side;
                _busy = true;
            }
            Raise(false);
            bool pulse = false;
            try
            {
                pulse = Step();
            }
            catch (Exception ex)
            {
                ErrorLog.Error("Poly REST: work {0}", ex.Message);
                ConsoleLine("Work threw " + ex.GetType().Name + " " + ex.Message);
                lock (_sync)
                {
                    _fail = true;
                    _status = "Error";
                }
            }
            bool more;
            lock (_sync)
            {
                _busy = false;
                more = !_stopping && (_connectReq || _disconnectReq || _sendReq || _queryReq);
                _busySide = more ? (side == 1 ? 2 : 1) : 0;
            }
            Raise(pulse);
            if (!more || next == null)
                return;
            try { next.Reset(10, Crestron.SimplSharp.Timeout.Infinite); }
            catch (Exception ex) { ErrorLog.Error("Poly REST: rearm {0}", ex.Message); }
        }

        private bool Step()
        {
            bool disconnect;
            bool connect;
            bool send;
            bool query;
            bool userPulse;
            lock (_sync)
            {
                disconnect = _disconnectReq;
                connect = _connectReq;
                send = _sendReq && !disconnect;
                query = _queryReq && !disconnect && !connect && !send;
                userPulse = _userPulse && (send || query);
                if (disconnect)
                    _disconnectReq = false;
                if (connect)
                    _connectReq = false;
                if (send)
                    _sendReq = false;
                if (query)
                    _queryReq = false;
                if (userPulse)
                    _userPulse = false;
            }
            if (disconnect)
            {
                DoDisconnect();
                return false;
            }
            if (connect)
            {
                DoLogin();
                return false;
            }
            if (send)
            {
                if (!Authed() && !DoLogin())
                    return userPulse;
                DoSend();
                return userPulse;
            }
            if (query)
            {
                if (!Authed() && !DoLogin())
                    return userPulse;
                DoQuery();
                return userPulse;
            }
            return false;
        }

        private bool Authed()
        {
            lock (_sync)
                return _authed;
        }

        private void DoDisconnect()
        {
            bool hadSession = Authed();
            if (hadSession)
                RequestOnce("DELETE", "/rest/session", "", true);
            lock (_sync)
            {
                _cookies.Clear();
                _authed = false;
                _fail = false;
                _inMeeting = false;
                _muted = false;
                _volume = 0;
                _httpCode = 0;
                _status = "Disconnected";
                _systemState = "";
                _callState = "IDLE";
                StoreBodyLocked("");
            }
        }

        private bool DoLogin()
        {
            string ip;
            string user;
            string password;
            lock (_sync)
            {
                ip = _ip;
                user = _user;
                password = _password;
                _cookies.Clear();
                _authed = false;
            }
            if (ip.Length == 0)
            {
                lock (_sync)
                {
                    _fail = true;
                    _status = "No IP address";
                }
                ConsoleLine("Login aborted, no IP address");
                return false;
            }
            string body = "{\"user\":\"" + JsonEscape(user) + "\",\"password\":\"" + JsonEscape(password) + "\"}";
            HttpResult result = RequestOnce("POST", "/rest/session", body, false);
            bool success = KeyIsTrue(result.Body, "success");
            int authFlag = KeyTri(result.Body, "isAuthenticated");
            bool ok = result.Ok && success && authFlag != 0;
            string sessionId = FirstString(result.Body, "sessionId");
            lock (_sync)
            {
                if (sessionId.Length > 0 && !_cookies.ContainsKey("session_id"))
                    _cookies["session_id"] = sessionId;
                _authed = ok && _cookies.Count > 0;
                _httpCode = result.Code;
                StoreBodyLocked(result.Body);
                if (_authed)
                {
                    _fail = false;
                    _status = "Authenticated";
                }
                else
                {
                    _fail = true;
                    _cookies.Clear();
                    if (result.Error.Length > 0)
                        _status = result.Error;
                    else if (!result.Ok)
                        _status = "Login failed HTTP " + result.Code.ToString();
                    else
                        _status = "Login rejected";
                }
            }
            bool authed = Authed();
            ConsoleLine("Login " + (authed ? "ok" : "failed")
                + " HTTP " + result.Code.ToString()
                + " success " + (success ? "true" : "false")
                + " isAuthenticated " + authFlag.ToString()
                + (result.Error.Length > 0 ? " error " + result.Error : ""));
            return authed;
        }

        private void DoSend()
        {
            string method;
            string path;
            string body;
            lock (_sync)
            {
                method = _method;
                path = _path;
                body = _body;
            }
            if (!KnownMethod(method))
            {
                lock (_sync)
                {
                    _fail = true;
                    _status = "Unknown method";
                    _httpCode = 0;
                }
                ConsoleLine("Send rejected, method " + method);
                return;
            }
            HttpResult result = Request("GET".Equals(Norm(method)) ? "GET" : Norm(method), path, body, true);
            lock (_sync)
            {
                _httpCode = result.Code;
                StoreBodyLocked(result.Body);
                if (result.Ok)
                {
                    _fail = false;
                    ApplyBodyLocked(result.Body);
                    _status = Norm(method) + " " + SafePath(path) + " HTTP " + result.Code.ToString();
                }
                else if (result.Error.Length > 0)
                {
                    _fail = true;
                    _status = result.Error;
                }
                else
                {
                    _fail = true;
                    _status = Norm(method) + " " + SafePath(path) + " HTTP " + result.Code.ToString();
                }
                if (_part[7].Length > 0 && result.Body != null && result.Body.Length > PartChars * PartCount)
                    _status = _status + " truncated";
            }
        }

        private void DoQuery()
        {
            int source;
            string custom;
            lock (_sync)
            {
                source = _source;
                custom = _statusPath;
            }

            bool confTried = false;
            bool confMissing = false;
            bool confOk = false;
            bool confMeet = false;
            bool sysTried = false;
            bool sysOk = false;
            bool sysMeet = false;
            string systemState = "";
            string callState = "";
            int muted = -1;
            int volume = -1;
            string shown = "";
            int shownCode = 0;
            bool haveShown = false;
            string failNote = "";

            if (source == 3)
            {
                HttpResult result = Request("GET", custom, "", true);
                haveShown = true;
                shown = result.Body;
                shownCode = result.Code;
                if (result.Ok)
                {
                    confOk = true;
                    confMeet = ConferenceActive(result.Body);
                    sysOk = true;
                    sysMeet = SystemInMeeting(result.Body);
                    systemState = DeviceState(result.Body);
                    callState = FirstCallState(result.Body);
                    muted = KeyTri(result.Body, "muted");
                    int vol;
                    if (TryInt(result.Body, "volume", out vol))
                        volume = vol;
                }
                else
                    failNote = result.Error.Length > 0 ? result.Error : "Status path HTTP " + result.Code.ToString();
            }
            else
            {
                if (source == 0 || source == 1)
                {
                    confTried = true;
                    HttpResult result = Request("GET", "/rest/conferences", "", true);
                    RememberShown(result, ref haveShown, ref shown, ref shownCode);
                    if (result.Ok)
                    {
                        confOk = true;
                        confMeet = ConferenceActive(result.Body);
                        callState = FirstCallState(result.Body);
                    }
                    else if (result.Code == 404)
                        confMissing = true;
                    else
                        failNote = result.Error.Length > 0 ? result.Error : "Conferences HTTP " + result.Code.ToString();
                }
                if (source == 0 || source == 2)
                {
                    sysTried = true;
                    HttpResult result = Request("GET", "/rest/system", "", true);
                    RememberShown(result, ref haveShown, ref shown, ref shownCode);
                    if (result.Ok)
                    {
                        sysOk = true;
                        sysMeet = SystemInMeeting(result.Body);
                        systemState = DeviceState(result.Body);
                    }
                    else if (failNote.Length == 0)
                        failNote = result.Error.Length > 0 ? result.Error : "System HTTP " + result.Code.ToString();
                }
                if (source == 0)
                {
                    HttpResult result = Request("GET", "/rest/audio", "", true);
                    if (result.Ok)
                    {
                        muted = KeyTri(result.Body, "muted");
                        int vol;
                        if (TryInt(result.Body, "volume", out vol))
                            volume = vol;
                    }
                }
            }

            lock (_sync)
            {
                if (confOk)
                    _inMeeting = confMeet || (sysOk && sysMeet);
                else if (sysOk && (confMissing || source == 2 || source == 3 || sysMeet))
                    _inMeeting = sysMeet;
                if (sysOk)
                    _systemState = systemState;
                if (confOk)
                    _callState = callState.Length > 0 ? callState : "IDLE";
                if (muted >= 0)
                    _muted = muted == 1;
                if (volume >= 0)
                {
                    if (volume > 100)
                        volume = 100;
                    _volume = volume;
                }
                if (haveShown)
                {
                    _httpCode = shownCode;
                    StoreBodyLocked(shown);
                }
                bool meetingFailed = (confTried && !confOk && !confMissing) || (sysTried && !sysOk) || (source == 3 && !confOk);
                if (meetingFailed)
                {
                    _fail = true;
                    _status = failNote.Length > 0 ? failNote : "Poll failed";
                }
                else
                {
                    _fail = false;
                    _status = PollStatusLocked();
                }
            }
            ConsoleLine("Poll " + StatusText());
        }

        private static void RememberShown(HttpResult result, ref bool haveShown, ref string shown, ref int shownCode)
        {
            bool better = result.Ok && (shownCode < 200 || shownCode > 299);
            if (!haveShown || better)
            {
                haveShown = true;
                shown = result.Body;
                shownCode = result.Code;
            }
        }

        private string PollStatusLocked()
        {
            string meet = _inMeeting ? "In meeting" : "Not in meeting";
            string system = _systemState.Length > 0 ? _systemState : "-";
            string call = _callState.Length > 0 ? _callState : "IDLE";
            string audio = _muted ? "Muted" : "Unmuted";
            return meet + ". System " + system + ". Call " + call + ". " + audio + " " + _volume.ToString();
        }

        private void ApplyBodyLocked(string json)
        {
            if (json == null || json.Length == 0)
                return;
            if (json.IndexOf("\"isActive\"") >= 0 || json.IndexOf("\"inMeeting\"") >= 0
                || json.IndexOf("\"InMeeting\"") >= 0)
                _inMeeting = ConferenceActive(json) || SystemInMeeting(json);
            if (json.IndexOf("\"systemName\"") >= 0 || json.IndexOf("\"softwareVersion\"") >= 0)
            {
                string state = DeviceState(json);
                if (state.Length > 0)
                    _systemState = state;
                if (SystemInMeeting(json))
                    _inMeeting = true;
            }
            int muted = KeyTri(json, "muted");
            if (muted >= 0 && json.IndexOf("\"volume\"") >= 0)
                _muted = muted == 1;
            int vol;
            if (TryInt(json, "volume", out vol))
            {
                if (vol < 0)
                    vol = 0;
                if (vol > 100)
                    vol = 100;
                _volume = vol;
            }
        }

        private HttpResult Request(string method, string path, string body, bool relogin)
        {
            HttpResult result = RequestOnce(method, path, body, true);
            if (relogin && (result.Code == 401 || result.Code == 403))
            {
                ConsoleLine("HTTP " + result.Code.ToString() + " on " + SafePath(path) + ", logging in again");
                lock (_sync)
                    _authed = false;
                if (DoLogin())
                    result = RequestOnce(method, path, body, true);
            }
            return result;
        }

        private HttpResult RequestOnce(string method, string path, string body, bool withSession)
        {
            HttpResult result = new HttpResult();
            result.Body = "";
            result.Error = "";
            string ip;
            int port;
            bool insecure;
            string cookie;
            string xsrf;
            lock (_sync)
            {
                ip = _ip;
                port = _port;
                insecure = _insecure;
                cookie = withSession ? CookieHeaderLocked() : "";
                xsrf = withSession ? XsrfLocked() : "";
            }
            if (ip.Length == 0)
            {
                result.Error = "No IP address";
                ConsoleLine(Norm(method) + " " + SafePath(path) + " aborted, no IP address");
                return result;
            }
            string url = "https://" + ip + ":" + port.ToString() + NormalizePath(path);
            ConsoleLine(Norm(method) + " " + url
                + " tls " + (insecure ? "allow-self-signed" : "verify")
                + " cookie " + (cookie.Length > 0 ? "yes" : "no")
                + " xsrf " + (xsrf.Length > 0 ? "yes" : "no"));
            HttpsClient client = new HttpsClient();
            try
            {
                client.TimeoutEnabled = true;
                client.Timeout = HttpTimeoutSeconds;
                client.KeepAlive = false;
                client.AllowAutoRedirect = false;
                client.UseDeviceCA = false;
                client.HostVerification = !insecure;
                client.PeerVerification = !insecure;
                client.IncludeHeaders = true;
                client.UserAgent = "Crestron PolyRest/1.0";

                HttpsClientRequest request = new HttpsClientRequest();
                request.Url.Parse(url);
                request.RequestType = ToRequestType(method);
                request.Header.SetHeaderValue("Accept", "application/json");
                request.Header.SetHeaderValue("X-Requested-With", "XMLHttpRequest");
                string origin = "https://" + ip + ":" + port.ToString();
                request.Header.SetHeaderValue("Origin", origin);
                request.Header.SetHeaderValue("Referer", origin + "/");
                if (cookie.Length > 0)
                    request.Header.SetHeaderValue("Cookie", cookie);
                if (xsrf.Length > 0 && NeedsXsrf(method))
                    request.Header.SetHeaderValue("X-XSRF-TOKEN", xsrf);
                if (body != null && body.Length > 0)
                {
                    request.Header.SetHeaderValue("Content-Type", "application/json");
                    request.ContentString = body;
                }
                else if (NeedsXsrf(method))
                    request.Header.SetHeaderValue("Content-Type", "application/json");

                HttpsClientResponse http = client.Dispatch(request);
                if (http == null)
                {
                    result.Error = "No response";
                    ConsoleLine(Norm(method) + " " + SafePath(path) + " no response object");
                    return result;
                }
                result.Code = http.Code;
                string raw = http.ContentString ?? "";
                string headers;
                result.Body = SplitHeaders(raw, out headers);
                TakeCookies(headers);
                TakeHeaderCookie(http);
                if (result.Body.Length > MaxBodyChars)
                    result.Body = result.Body.Substring(0, MaxBodyChars);
                result.Ok = result.Code >= 200 && result.Code <= 299;
                TraceResult(method, path, raw, result);
                return result;
            }
            catch (Exception ex)
            {
                ErrorLog.Error("Poly REST: {0} {1} {2}", method, SafePath(path), ex.Message);
                ConsoleLine(Norm(method) + " " + SafePath(path) + " threw " + ex.GetType().Name + " " + ex.Message);
                result.Error = "Network error";
                return result;
            }
            finally
            {
                client.Dispose();
            }
        }

        private void TakeHeaderCookie(HttpsClientResponse http)
        {
            if (http == null || http.Header == null)
                return;
            try
            {
                foreach (object item in http.Header)
                {
                    HttpsHeader header = item as HttpsHeader;
                    if (header == null || header.Name == null)
                        continue;
                    if (!header.Name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrEmpty(header.Value))
                        AbsorbSetCookie(header.Value);
                }
            }
            catch (Exception ex)
            {
                if (!_cookieHeaderBroken)
                {
                    _cookieHeaderBroken = true;
                    ErrorLog.Error("Poly REST: Set-Cookie list {0}", ex.Message);
                }
            }
            try
            {
                string dump = http.Header.ToString();
                if (!string.IsNullOrEmpty(dump))
                    TakeCookies(dump);
                string one = http.Header.GetHeaderValue("Set-Cookie");
                if (!string.IsNullOrEmpty(one))
                    AbsorbSetCookie(one);
            }
            catch (Exception ex)
            {
                ErrorLog.Error("Poly REST: Set-Cookie header {0}", ex.Message);
            }
        }

        private void TakeCookies(string headers)
        {
            if (string.IsNullOrEmpty(headers))
                return;
            int i = 0;
            while (i < headers.Length)
            {
                int nl = headers.IndexOf('\n', i);
                if (nl < 0)
                    nl = headers.Length;
                string line = headers.Substring(i, nl - i).Trim();
                i = nl + 1;
                if (line.StartsWith("Set-Cookie:", StringComparison.OrdinalIgnoreCase))
                    AbsorbSetCookie(line.Substring(11).Trim());
            }
        }

        private void AbsorbSetCookie(string setCookie)
        {
            if (string.IsNullOrEmpty(setCookie))
                return;
            string text = setCookie.Trim();
            if (text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"')
                text = text.Substring(1, text.Length - 2);
            int i = 0;
            while (i < text.Length)
            {
                while (i < text.Length && (text[i] == ' ' || text[i] == ',' || text[i] == ';' || text[i] == '"'))
                    i++;
                int eq = text.IndexOf('=', i);
                if (eq < 0)
                    return;
                string name = text.Substring(i, eq - i).Trim().Trim('"');
                int valEnd = eq + 1;
                while (valEnd < text.Length && text[valEnd] != ';')
                    valEnd++;
                if (!IsCookieName(name))
                {
                    i = valEnd + 1;
                    continue;
                }
                string val = text.Substring(eq + 1, valEnd - (eq + 1)).Trim().Trim('"');
                lock (_sync)
                    _cookies[name] = val;
                i = valEnd + 1;
            }
        }

        private static bool IsCookieName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            string lower = name.ToLowerInvariant();
            if (lower == "path" || lower == "domain" || lower == "expires" || lower == "max-age"
                || lower == "secure" || lower == "httponly" || lower == "samesite"
                || lower == "version" || lower == "comment" || lower == "priority")
                return false;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c <= ' ' || c == ';' || c == ',' || c == '"' || c == '=')
                    return false;
            }
            return true;
        }

        private void TraceResult(string method, string path, string raw, HttpResult result)
        {
            string names;
            lock (_sync)
                names = CookieNamesLocked();
            bool session = NormalizePath(path).IndexOf("/rest/session", StringComparison.OrdinalIgnoreCase) >= 0;
            string shown = session ? "body hidden" : Snip(result.Body);
            string rawKind = raw != null && raw.StartsWith("HTTP/") ? "headers+body" : "body-only";
            ConsoleLine(Norm(method) + " " + SafePath(path)
                + " HTTP " + result.Code.ToString()
                + " bytes " + (result.Body == null ? "0" : result.Body.Length.ToString())
                + " raw " + rawKind
                + " cookies [" + names + "]"
                + (result.Error.Length > 0 ? " error " + result.Error : "")
                + " " + shown);
        }

        private string CookieNamesLocked()
        {
            if (_cookies.Count == 0)
                return "";
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> pair in _cookies)
            {
                if (sb.Length > 0)
                    sb.Append(",");
                sb.Append(pair.Key);
            }
            return sb.ToString();
        }

        private void ConsoleLine(string line)
        {
            bool debug;
            lock (_sync)
                debug = _debug;
            if (!debug || line == null || line.Length == 0)
                return;
            string text = line.Replace("\r", " ").Replace("\n", " ");
            int i = 0;
            while (i < text.Length)
            {
                int n = text.Length - i;
                if (n > 180)
                    n = 180;
                CrestronConsole.PrintLine("Poly REST: " + text.Substring(i, n));
                i += n;
            }
        }

        private static string Snip(string text)
        {
            if (string.IsNullOrEmpty(text))
                return "";
            string s = text.Replace("\r", " ").Replace("\n", " ");
            if (s.Length > 1200)
                s = s.Substring(0, 1200) + "...";
            return s;
        }

        private string CookieHeaderLocked()
        {
            if (_cookies.Count == 0)
                return "";
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> pair in _cookies)
            {
                if (sb.Length > 0)
                    sb.Append("; ");
                sb.Append(pair.Key);
                sb.Append('=');
                sb.Append(pair.Value);
            }
            return sb.ToString();
        }

        private string XsrfLocked()
        {
            foreach (KeyValuePair<string, string> pair in _cookies)
            {
                if (string.Compare(pair.Key, "XSRF-TOKEN", StringComparison.OrdinalIgnoreCase) == 0)
                    return pair.Value ?? "";
            }
            return "";
        }

        private void StoreBodyLocked(string body)
        {
            if (body == null)
                body = "";
            if (body.Length > PartChars * PartCount)
                body = body.Substring(0, PartChars * PartCount);
            for (int i = 0; i < PartCount; i++)
            {
                int start = i * PartChars;
                if (start >= body.Length)
                    _part[i] = "";
                else
                {
                    int len = body.Length - start;
                    if (len > PartChars)
                        len = PartChars;
                    _part[i] = body.Substring(start, len);
                }
            }
        }

        private void Raise(bool allowPulse)
        {
            PolyStateHandler handler;
            ushort connected;
            ushort authenticated;
            ushort inMeeting;
            ushort muted;
            ushort busy;
            ushort fail;
            ushort ready;
            ushort volume;
            ushort code;
            bool changed;
            lock (_sync)
            {
                handler = _handlers;
                connected = (ushort)(_wantConnect && _authed ? 1 : 0);
                authenticated = (ushort)(_authed ? 1 : 0);
                inMeeting = (ushort)(_inMeeting ? 1 : 0);
                muted = (ushort)(_muted ? 1 : 0);
                busy = (ushort)(_busy ? 1 : 0);
                fail = (ushort)(_fail ? 1 : 0);
                ready = (ushort)(allowPulse ? 1 : 0);
                volume = (ushort)_volume;
                code = (ushort)_httpCode;
                changed = !_published || allowPulse || SnapshotChanged(connected, authenticated, inMeeting, muted, fail, volume, code);
                if (changed)
                    RememberSnapshot(connected, authenticated, inMeeting, muted, fail, volume, code);
            }
            if (!changed || handler == null)
                return;
            try
            {
                handler(connected, authenticated, inMeeting, muted, busy, fail, ready, volume, code);
            }
            catch (Exception ex)
            {
                ErrorLog.Error("Poly REST: callback {0}", ex.Message);
            }
        }

        private bool SnapshotChanged(ushort connected, ushort authenticated, ushort inMeeting, ushort muted, ushort fail, ushort volume, ushort code)
        {
            if (_pConnected != connected || _pAuthenticated != authenticated || _pInMeeting != inMeeting
                || _pMuted != muted || _pFail != fail || _pVolume != volume || _pCode != code)
                return true;
            if ((_pStatus ?? "") != (_status ?? ""))
                return true;
            if ((_pSystem ?? "") != (_systemState ?? ""))
                return true;
            if ((_pCall ?? "") != (_callState ?? ""))
                return true;
            for (int i = 0; i < PartCount; i++)
            {
                if ((_pPart[i] ?? "") != (_part[i] ?? ""))
                    return true;
            }
            return false;
        }

        private void RememberSnapshot(ushort connected, ushort authenticated, ushort inMeeting, ushort muted, ushort fail, ushort volume, ushort code)
        {
            _published = true;
            _pConnected = connected;
            _pAuthenticated = authenticated;
            _pInMeeting = inMeeting;
            _pMuted = muted;
            _pFail = fail;
            _pVolume = volume;
            _pCode = code;
            _pStatus = _status ?? "";
            _pSystem = _systemState ?? "";
            _pCall = _callState ?? "";
            for (int i = 0; i < PartCount; i++)
                _pPart[i] = _part[i] ?? "";
        }

        private void QueueWork()
        {
            int side;
            lock (_sync)
            {
                if (_stopping)
                    return;
                side = _busySide;
            }
            try
            {
                EnsureWorkTimers();
                CTimer timer = side == 1 ? _workB : _workA;
                timer.Reset(10, Crestron.SimplSharp.Timeout.Infinite);
            }
            catch (Exception ex)
            {
                ErrorLog.Error("Poly REST: queue {0}", ex.Message);
            }
        }

        private void EnsureWorkTimers()
        {
            if (_workA != null)
                return;
            lock (_sync)
            {
                if (_workA != null)
                    return;
                long idle = Crestron.SimplSharp.Timeout.Infinite;
                _workA = new CTimer(OnWorkA, null, idle);
                _workB = new CTimer(OnWorkB, null, idle);
            }
        }

        private void ArmPoll()
        {
            int seconds;
            bool run;
            lock (_sync)
            {
                seconds = _pollSeconds;
                run = _wantConnect && !_stopping;
            }
            if (!run)
            {
                StopPoll();
                return;
            }
            int ms = seconds * 1000;
            try
            {
                if (_pollTimer == null)
                    _pollTimer = new CTimer(OnPoll, null, ms, ms);
                else
                    _pollTimer.Reset(ms, ms);
            }
            catch (Exception ex)
            {
                ErrorLog.Error("Poly REST: poll {0}", ex.Message);
            }
        }

        private void StopPoll()
        {
            CTimer timer = _pollTimer;
            if (timer == null)
                return;
            try { timer.Stop(); }
            catch (Exception ex) { ErrorLog.Error("Poly REST: stop poll {0}", ex.Message); }
        }

        private struct HttpResult
        {
            public int Code;
            public string Body;
            public string Error;
            public bool Ok;
        }

        private static bool NeedsXsrf(string method)
        {
            string m = Norm(method);
            return m == "POST" || m == "PUT" || m == "DELETE" || m == "PATCH";
        }

        private static bool KnownMethod(string method)
        {
            string m = Norm(method);
            return m == "GET" || m == "POST" || m == "PUT" || m == "DELETE" || m == "PATCH" || m == "HEAD";
        }

        private static string Norm(string method)
        {
            if (method == null)
                return "";
            return method.Trim().ToUpperInvariant();
        }

        private static RequestType ToRequestType(string method)
        {
            string m = Norm(method);
            if (m == "POST")
                return RequestType.Post;
            if (m == "PUT")
                return RequestType.Put;
            if (m == "DELETE")
                return RequestType.Delete;
            if (m == "PATCH")
                return RequestType.Patch;
            if (m == "HEAD")
                return RequestType.Head;
            return RequestType.Get;
        }

        private static string NormalizePath(string path)
        {
            string p = (path ?? "").Trim();
            if (p.Length == 0)
                return "/";
            if (p[0] != '/')
                p = "/" + p;
            return p;
        }

        private static string SafePath(string path)
        {
            string p = NormalizePath(path);
            if (p.Length > 80)
                p = p.Substring(0, 80);
            return p;
        }

        private static string SplitHeaders(string raw, out string headers)
        {
            headers = "";
            if (string.IsNullOrEmpty(raw))
                return "";
            if (!raw.StartsWith("HTTP/"))
                return raw;
            int sep = raw.IndexOf("\r\n\r\n");
            int cut = 4;
            if (sep < 0)
            {
                sep = raw.IndexOf("\n\n");
                cut = 2;
            }
            if (sep < 0)
                return raw;
            headers = raw.Substring(0, sep);
            return raw.Substring(sep + cut);
        }

        private static string JsonEscape(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "";
            StringBuilder sb = new StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\' || c == '"')
                {
                    sb.Append('\\');
                    sb.Append(c);
                }
                else if (c == '\r')
                    sb.Append("\\r");
                else if (c == '\n')
                    sb.Append("\\n");
                else if (c == '\t')
                    sb.Append("\\t");
                else if (c < 32)
                    continue;
                else
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static bool ConferenceActive(string json)
        {
            if (KeyIsTrue(json, "isActive"))
                return true;
            if (InMeetingFlag(json))
                return true;
            return AnyMeetingState(json);
        }

        private static bool SystemInMeeting(string json)
        {
            if (InMeetingFlag(json))
                return true;
            return IsMeetingState(DeviceState(json));
        }

        private static bool InMeetingFlag(string json)
        {
            return KeyIsTrue(json, "inMeeting") || KeyIsTrue(json, "InMeeting") || KeyIsTrue(json, "in_meeting");
        }

        private static bool AnyMeetingState(string json)
        {
            int from = 0;
            string value;
            int next;
            while (NextString(json, "state", from, out value, out next))
            {
                if (IsMeetingState(value))
                    return true;
                from = next;
            }
            return false;
        }

        private static string FirstCallState(string json)
        {
            int from = 0;
            string value;
            int next;
            while (NextString(json, "state", from, out value, out next))
            {
                if (IsMeetingState(value))
                    return value;
                from = next;
            }
            return "IDLE";
        }

        private static string DeviceState(string json)
        {
            string known = "";
            string last = "";
            int from = 0;
            string value;
            int next;
            while (NextString(json, "state", from, out value, out next))
            {
                last = value;
                if (IsDeviceState(value) || IsMeetingState(value))
                    known = value;
                from = next;
            }
            if (known.Length > 0)
                return known;
            return last;
        }

        private static bool IsMeetingState(string state)
        {
            string s = Canon(state);
            return s == "CONNECTED" || s == "CONNECTING" || s == "RINGING"
                || s == "INCALL" || s == "IN_CALL" || s == "INMEETING"
                || s == "IN_MEETING" || s == "IN_A_CALL"
                || s == "INCOMING" || s == "INCOMINGCALL" || s == "INCOMING_CALL";
        }

        private static bool IsDeviceState(string state)
        {
            string s = Canon(state);
            return s == "READY" || s == "ASLEEP" || s == "SLEEPING" || s == "AWAKE"
                || s == "IDLE" || s == "UPDATING" || s == "UPDATE";
        }

        private static string Canon(string state)
        {
            if (state == null)
                return "";
            return state.Trim().ToUpperInvariant();
        }

        /* 1 true, 0 false, -1 missing */
        private static int KeyTri(string json, string key)
        {
            int from = 0;
            int found = -1;
            while (from < (json == null ? 0 : json.Length))
            {
                int at = IndexKey(json, key, from);
                if (at < 0)
                    break;
                int colon = json.IndexOf(':', at);
                if (colon < 0)
                    break;
                int j = colon + 1;
                while (j < json.Length && char.IsWhiteSpace(json[j]))
                    j++;
                if (StartsAt(json, j, "true"))
                    found = 1;
                else if (StartsAt(json, j, "false"))
                    found = 0;
                from = j + 1;
            }
            return found;
        }

        private static bool KeyIsTrue(string json, string key)
        {
            return KeyTri(json, key) == 1;
        }

        private static string FirstString(string json, string key)
        {
            string value;
            int next;
            if (!NextString(json, key, 0, out value, out next))
                return "";
            return value;
        }

        private static bool TryInt(string json, string key, out int value)
        {
            value = 0;
            int at = IndexKey(json, key, 0);
            if (at < 0 || json == null)
                return false;
            int colon = json.IndexOf(':', at);
            if (colon < 0)
                return false;
            int j = colon + 1;
            while (j < json.Length && char.IsWhiteSpace(json[j]))
                j++;
            int start = j;
            if (j < json.Length && (json[j] == '-' || json[j] == '+'))
                j++;
            int digits = j;
            while (j < json.Length && char.IsDigit(json[j]))
                j++;
            if (j == digits)
                return false;
            try
            {
                value = int.Parse(json.Substring(start, j - start));
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool NextString(string json, string key, int start, out string value, out int next)
        {
            value = "";
            next = start;
            if (json == null)
                return false;
            int from = start;
            if (from < 0)
                from = 0;
            while (from < json.Length)
            {
                int at = IndexKey(json, key, from);
                if (at < 0)
                    return false;
                int colon = json.IndexOf(':', at);
                if (colon < 0)
                    return false;
                int j = colon + 1;
                while (j < json.Length && char.IsWhiteSpace(json[j]))
                    j++;
                next = colon + 1;
                if (j < json.Length && json[j] == '"')
                {
                    value = ReadJsonString(json, j, out next);
                    return true;
                }
                from = colon + 1;
            }
            return false;
        }

        private static string ReadJsonString(string json, int quote, out int next)
        {
            StringBuilder sb = new StringBuilder();
            int j = quote + 1;
            while (j < json.Length)
            {
                char c = json[j];
                if (c == '"')
                {
                    next = j + 1;
                    return sb.ToString();
                }
                if (c == '\\' && j + 1 < json.Length)
                {
                    char n = json[j + 1];
                    if (n == '"' || n == '\\' || n == '/')
                        sb.Append(n);
                    else if (n == 'n')
                        sb.Append('\n');
                    else if (n == 'r')
                        sb.Append('\r');
                    else if (n == 't')
                        sb.Append('\t');
                    else
                        sb.Append(n);
                    j += 2;
                    continue;
                }
                sb.Append(c);
                j++;
            }
            next = json.Length;
            return sb.ToString();
        }

        private static int IndexKey(string json, string key, int start)
        {
            if (json == null || key == null || start < 0)
                return -1;
            if (start > json.Length)
                return -1;
            return json.IndexOf("\"" + key + "\"", start, StringComparison.Ordinal);
        }

        private static bool StartsAt(string json, int index, string word)
        {
            if (json == null || word == null || index < 0)
                return false;
            if (index + word.Length > json.Length)
                return false;
            return string.Compare(json, index, word, 0, word.Length, StringComparison.Ordinal) == 0;
        }
    }
}
