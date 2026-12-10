using System;
using System.Text;
using Crestron.SimplSharp;
using Crestron.SimplSharp.CrestronSockets;

namespace UdpCensusServerLib
{
    public delegate void ServerCensusHandler(ushort enabled, ushort polling, ushort count);
    public delegate void ServerRowHandler(ushort index, SimplSharpString ip, SimplSharpString mac, SimplSharpString uid, SimplSharpString data, ushort online);
    public delegate void ServerNoticeHandler(SimplSharpString text);

    public class UdpCensusServer
    {
        public const int MaxClients = 64;
        private const int BufferSize = 512;
        private const int PublishMs = 250;
        private const int MinWindowMs = 500;
        private const int DefaultWindowMs = 3000;
        private const int MaxWindowMs = 30000;
        private const int DefaultPort = 50001;
        private const int RowUnchanged = 0;
        private const int RowAdded = 2;

        private sealed class Peer
        {
            public string Key;
            public string Ip;
            public string Mac;
            public string Uid;
            public string Data;
            public bool Seen;
            public int Misses;
            public int Seq;
        }

        private readonly object _sync = new object();
        private readonly Peer[] _peers = new Peer[MaxClients];
        private readonly int[] _order = new int[MaxClients];
        private readonly CTimer _intervalTimer;
        private readonly CTimer _windowTimer;
        private readonly CTimer _publishTimer;
        private bool _intervalArmed;
        private UDPServer _udp;
        private bool _open;
        private bool _stopping;
        private bool _polling;
        private bool _publishQueued;
        private int _port = DefaultPort;
        private int _intervalMs;
        private int _windowMs = DefaultWindowMs;
        private int _count;
        private int _nextSeq = 1;
        private int _missLimit = 3;
        private int _sort = 1;
        private string _localIp = "";

        private ServerCensusHandler _censusHandlers;
        private ServerRowHandler _rowHandlers;
        private ServerNoticeHandler _noticeHandlers;

        public ServerCensusHandler OnCensus
        {
            get { return null; }
            set
            {
                if (value != null)
                    _censusHandlers = (ServerCensusHandler)Delegate.Combine(_censusHandlers, value);
            }
        }

        public ServerRowHandler OnRow
        {
            get { return null; }
            set
            {
                if (value != null)
                    _rowHandlers = (ServerRowHandler)Delegate.Combine(_rowHandlers, value);
            }
        }

        public ServerNoticeHandler OnNotice
        {
            get { return null; }
            set
            {
                if (value != null)
                    _noticeHandlers = (ServerNoticeHandler)Delegate.Combine(_noticeHandlers, value);
            }
        }

        public UdpCensusServer()
        {
            _intervalTimer = new CTimer(OnInterval, null, Timeout.Infinite);
            _windowTimer = new CTimer(OnWindow, null, Timeout.Infinite);
            _publishTimer = new CTimer(OnPublish, null, Timeout.Infinite);
            CrestronEnvironment.ProgramStatusEventHandler += OnProgramStatus;
        }

        public void Configure(ushort port, ushort intervalHundredths, ushort windowHundredths, ushort misses, ushort sort)
        {
            bool reopen = false;
            lock (_sync)
            {
                if (_stopping)
                    return;
                int nextPort = port;
                if (nextPort < 1024 || nextPort > 65535)
                    nextPort = DefaultPort;
                if (nextPort != _port)
                {
                    _port = nextPort;
                    reopen = _open;
                }
                _intervalMs = HundredthsToMs(intervalHundredths, 0, 600000);
                if (_intervalMs > 0 && _intervalMs < 1000)
                    _intervalMs = 1000;
                int window = HundredthsToMs(windowHundredths, MinWindowMs, MaxWindowMs);
                if (windowHundredths == 0)
                    window = DefaultWindowMs;
                _windowMs = window;
                _missLimit = misses < 1 ? 1 : misses;
                _sort = sort >= 1 && sort <= 3 ? sort : 1;
                SortLocked();
                ArmIntervalLocked();
            }
            if (reopen)
            {
                CloseSocket();
                OpenSocket();
                return;
            }
            PollIfOpen();
            PublishNow();
        }

        public void Open()
        {
            OpenSocket();
        }

        public void Close()
        {
            CloseSocket();
            PublishNow();
        }

        public void PollNow()
        {
            UDPServer socket;
            int port;
            lock (_sync)
            {
                if (_stopping || !_open || _udp == null)
                    return;
                BeginWindowLocked();
                socket = _udp;
                port = _port;
            }
            Send(socket, Encoding.ASCII.GetBytes("?POLL"), "255.255.255.255", port);
            PublishNow();
            SchedulePublish();
        }

        private void OpenSocket()
        {
            UDPServer previous = null;
            UDPServer created = null;
            int port;
            lock (_sync)
            {
                if (_stopping)
                    return;
                if (_open && _udp != null)
                    return;
                port = _port;
                previous = _udp;
                _udp = null;
                _open = false;
            }
            Disable(previous);
            try
            {
                created = new UDPServer("0.0.0.0", port, BufferSize, EthernetAdapterType.EthernetLANAdapter, port);
                SocketErrorCodes err = created.EnableUDPServer();
                if (err != SocketErrorCodes.SOCKET_OK && err != SocketErrorCodes.SOCKET_OPERATION_PENDING)
                {
                    ErrorLog.Error("UdpCensusServer: UDP enable failed ({0})", err);
                    Disable(created);
                    created = null;
                }
                else
                {
                    created.ClearIncomingDataBuffer = true;
                    AcceptAny(created);
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Error("UdpCensusServer: UDP enable: {0}", ex.Message);
                created = null;
            }

            lock (_sync)
            {
                if (_stopping || created == null)
                {
                    _open = false;
                    _udp = null;
                }
                else
                {
                    _udp = created;
                    _open = true;
                    RefreshLocalIpLocked();
                    try { created.ReceiveDataAsync(OnUdp); }
                    catch (Exception ex) { ErrorLog.Error("UdpCensusServer: receive arm: {0}", ex.Message); }
                    ArmIntervalLocked();
                }
            }
            if (created != null && !_open)
                Disable(created);
            PublishNow();
            PollIfOpen();
        }

        private void CloseSocket()
        {
            UDPServer socket;
            lock (_sync)
            {
                _open = false;
                _polling = false;
                _publishQueued = false;
                socket = _udp;
                _udp = null;
                _intervalArmed = false;
                try { _windowTimer.Stop(); } catch (Exception) { }
                try { _publishTimer.Stop(); } catch (Exception) { }
            }
            Disable(socket);
        }

        private void OnUdp(UDPServer server, int bytes)
        {
            string from = "";
            string text = "";
            bool mine = false;
            lock (_sync) { mine = server == _udp && _open; }
            if (!mine)
                return;
            try
            {
                if (bytes > 0 && server.IncomingDataBuffer != null)
                {
                    int n = bytes;
                    if (n > server.IncomingDataBuffer.Length)
                        n = server.IncomingDataBuffer.Length;
                    from = server.IPAddressLastMessageReceivedFrom ?? "";
                    text = Encoding.ASCII.GetString(server.IncomingDataBuffer, 0, n);
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Error("UdpCensusServer: receive: {0}", ex.Message);
            }
            Rearm(server);
            if (text.Length > 0)
                HandlePacket(text, from);
        }

        private void HandlePacket(string raw, string from)
        {
            string text = Clean(raw, 400);
            if (text.Length == 0)
                return;
            int hereAt = text.IndexOf("!HERE,", StringComparison.Ordinal);
            if (hereAt > 0)
                text = text.Substring(hereAt);
            if (!text.StartsWith("!HERE,", StringComparison.Ordinal))
                return;

            string mac;
            string uid;
            string data;
            SplitHere(text, out mac, out uid, out data);
            int row = RowUnchanged;
            bool polling = false;
            string added = null;
            string removed = null;
            lock (_sync)
            {
                polling = _polling;
                if (!polling)
                    return;
                string localIp = _localIp;
                string ip = Clean(from, 45);
                if (ip.Length > 0 && string.Compare(ip, localIp, StringComparison.Ordinal) == 0)
                    return;
                row = UpsertLocked(KeyFor(uid, mac, ip), ip, mac, uid, data, out removed);
                if (row == RowAdded)
                    added = RowLabel(uid, ip);
            }
            if (!polling)
                return;
            if (removed != null)
                PostNotice("UdpCensusServer: removed " + removed);
            if (added != null)
                PostNotice("UdpCensusServer: added " + added);
            if (row != RowUnchanged)
                SchedulePublish();
        }

        private void BeginWindowLocked()
        {
            for (int i = 0; i < _count; i++)
            {
                if (_peers[i] != null)
                    _peers[i].Seen = false;
            }
            _polling = true;
            try { _windowTimer.Reset(_windowMs); }
            catch (Exception ex) { ErrorLog.Error("UdpCensusServer: window timer: {0}", ex.Message); }
        }

        private void OnWindow(object state)
        {
            string[] removed = new string[MaxClients];
            int gone = 0;
            lock (_sync)
            {
                if (!_polling)
                    return;
                gone = ApplyMissesLocked(removed);
                _polling = false;
                SortLocked();
            }
            PublishNow();
            for (int i = 0; i < gone; i++)
                PostNotice("UdpCensusServer: removed " + removed[i]);
        }

        private int ApplyMissesLocked(string[] removed)
        {
            int gone = 0;
            int write = 0;
            for (int i = 0; i < _count; i++)
            {
                Peer row = _peers[i];
                if (row == null)
                    continue;
                if (row.Seen)
                    row.Misses = 0;
                else
                    row.Misses = row.Misses + 1;
                if (row.Misses >= _missLimit)
                {
                    if (removed != null && gone < removed.Length)
                        removed[gone] = RowLabel(row.Uid, row.Ip);
                    gone++;
                    continue;
                }
                _peers[write] = row;
                write++;
            }
            for (int i = write; i < _count; i++)
                _peers[i] = null;
            _count = write;
            return gone;
        }

        private void OnInterval(object state)
        {
            bool run;
            int period;
            lock (_sync)
            {
                run = _intervalArmed && _open && _intervalMs > 0 && !_stopping;
                period = _intervalMs;
            }
            if (!run)
                return;
            PollNow();
            lock (_sync)
            {
                if (!_intervalArmed || !_open || _intervalMs <= 0 || _stopping)
                    return;
                try { _intervalTimer.Reset(period); }
                catch (Exception ex) { ErrorLog.Error("UdpCensusServer: interval timer: {0}", ex.Message); }
            }
        }

        private void PollIfOpen()
        {
            bool poll;
            lock (_sync)
            {
                poll = _open && _intervalMs > 0 && !_stopping && _udp != null;
            }
            if (poll)
                PollNow();
        }

        private void OnPublish(object state)
        {
            lock (_sync) { _publishQueued = false; }
            PublishNow();
        }

        private void SchedulePublish()
        {
            bool start = false;
            lock (_sync)
            {
                if (!_publishQueued)
                {
                    _publishQueued = true;
                    start = true;
                }
            }
            if (!start)
                return;
            try { _publishTimer.Reset(PublishMs); }
            catch (Exception) { PublishNow(); }
        }

        private void PublishNow()
        {
            ushort enabled;
            ushort polling;
            ushort count;
            string[] ips = new string[MaxClients];
            string[] macs = new string[MaxClients];
            string[] uids = new string[MaxClients];
            string[] datas = new string[MaxClients];
            ushort[] online = new ushort[MaxClients];
            ServerCensusHandler census;
            ServerRowHandler rows;
            lock (_sync)
            {
                enabled = _open ? (ushort)1 : (ushort)0;
                polling = _polling ? (ushort)1 : (ushort)0;
                count = (ushort)_count;
                SortLocked();
                for (int i = 0; i < MaxClients; i++)
                {
                    ips[i] = "";
                    macs[i] = "";
                    uids[i] = "";
                    datas[i] = "";
                    online[i] = 0;
                    if (i < _count)
                    {
                        Peer row = _peers[_order[i]];
                        if (row != null)
                        {
                            ips[i] = row.Ip ?? "";
                            macs[i] = row.Mac ?? "";
                            uids[i] = row.Uid ?? "";
                            datas[i] = row.Data ?? "";
                            online[i] = 1;
                        }
                    }
                }
                census = _censusHandlers;
                rows = _rowHandlers;
            }
            if (census != null)
            {
                try { census(enabled, polling, count); }
                catch (Exception ex) { ErrorLog.Error("UdpCensusServer: OnCensus: {0}", ex.Message); }
            }
            if (rows == null)
                return;
            for (int i = 0; i < MaxClients; i++)
            {
                try
                {
                    rows((ushort)(i + 1), new SimplSharpString(ips[i]), new SimplSharpString(macs[i]), new SimplSharpString(uids[i]), new SimplSharpString(datas[i]), online[i]);
                }
                catch (Exception ex)
                {
                    ErrorLog.Error("UdpCensusServer: OnRow: {0}", ex.Message);
                    return;
                }
            }
        }

        private int UpsertLocked(string key, string ip, string mac, string uid, string data, out string removed)
        {
            removed = null;
            if (key == null || key.Length == 0)
                return RowUnchanged;
            for (int i = 0; i < _count; i++)
            {
                Peer row = _peers[i];
                if (row != null && row.Key == key)
                {
                    row.Ip = ip ?? "";
                    row.Mac = mac ?? "";
                    row.Uid = uid ?? "";
                    row.Data = data ?? "";
                    row.Seen = true;
                    row.Misses = 0;
                    return 1;
                }
            }
            if (_count >= MaxClients)
            {
                int oldest = 0;
                for (int i = 1; i < _count; i++)
                {
                    if (_peers[i] != null && _peers[oldest] != null && _peers[i].Seq < _peers[oldest].Seq)
                        oldest = i;
                }
                if (_peers[oldest] != null)
                    removed = RowLabel(_peers[oldest].Uid, _peers[oldest].Ip);
                for (int i = oldest; i < _count - 1; i++)
                    _peers[i] = _peers[i + 1];
                _peers[_count - 1] = null;
                _count--;
            }
            Peer created = new Peer();
            created.Key = key;
            created.Ip = ip ?? "";
            created.Mac = mac ?? "";
            created.Uid = uid ?? "";
            created.Data = data ?? "";
            created.Seen = true;
            created.Misses = 0;
            created.Seq = _nextSeq;
            _nextSeq++;
            _peers[_count] = created;
            _count++;
            SortLocked();
            return RowAdded;
        }

        private void SortLocked()
        {
            for (int i = 0; i < _count; i++)
                _order[i] = i;
            for (int i = 1; i < _count; i++)
            {
                int held = _order[i];
                int j = i;
                while (j > 0 && Compare(_peers[held], _peers[_order[j - 1]]) < 0)
                {
                    _order[j] = _order[j - 1];
                    j--;
                }
                _order[j] = held;
            }
        }

        private int Compare(Peer a, Peer b)
        {
            if (a == null && b == null)
                return 0;
            if (a == null)
                return 1;
            if (b == null)
                return -1;
            int field;
            if (_sort == 2)
                field = string.CompareOrdinal(a.Mac ?? "", b.Mac ?? "");
            else if (_sort == 3)
                field = string.CompareOrdinal(a.Uid ?? "", b.Uid ?? "");
            else
                field = CompareIp(a.Ip, b.Ip);
            if (field != 0)
                return field;
            return a.Seq.CompareTo(b.Seq);
        }

        private static int CompareIp(string left, string right)
        {
            int a0, a1, a2, a3, b0, b1, b2, b3;
            bool aOk = TryIp(left, out a0, out a1, out a2, out a3);
            bool bOk = TryIp(right, out b0, out b1, out b2, out b3);
            if (aOk && bOk)
            {
                if (a0 != b0) return a0.CompareTo(b0);
                if (a1 != b1) return a1.CompareTo(b1);
                if (a2 != b2) return a2.CompareTo(b2);
                return a3.CompareTo(b3);
            }
            return string.CompareOrdinal(left ?? "", right ?? "");
        }

        private static bool TryIp(string text, out int a, out int b, out int c, out int d)
        {
            a = b = c = d = 0;
            if (text == null)
                return false;
            string[] parts = text.Split('.');
            if (parts.Length != 4)
                return false;
            return ByteOf(parts[0], out a) && ByteOf(parts[1], out b) && ByteOf(parts[2], out c) && ByteOf(parts[3], out d);
        }

        private static bool ByteOf(string text, out int value)
        {
            value = 0;
            if (text == null || text.Length == 0 || text.Length > 3)
                return false;
            int n = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch < '0' || ch > '9')
                    return false;
                n = (n * 10) + (ch - '0');
            }
            if (n > 255)
                return false;
            value = n;
            return true;
        }

        private void ArmIntervalLocked()
        {
            _intervalArmed = _open && _intervalMs > 0 && !_stopping;
            if (!_intervalArmed)
                return;
            try { _intervalTimer.Reset(_intervalMs); }
            catch (Exception ex) { ErrorLog.Error("UdpCensusServer: interval timer: {0}", ex.Message); }
        }

        private string RefreshLocalIpLocked()
        {
            try
            {
                short adapter = (short)CrestronEthernetHelper.GetAdapterdIdForSpecifiedAdapterType(EthernetAdapterType.EthernetLANAdapter);
                string ip = CrestronEthernetHelper.GetEthernetParameter(CrestronEthernetHelper.ETHERNET_PARAMETER_TO_GET.GET_CURRENT_IP_ADDRESS, adapter);
                _localIp = Clean(ip, 45);
            }
            catch (Exception)
            {
                _localIp = "";
            }
            return _localIp;
        }

        private void Rearm(UDPServer server)
        {
            bool arm;
            lock (_sync) { arm = _open && server == _udp; }
            if (!arm)
                return;
            try { server.ReceiveDataAsync(OnUdp); }
            catch (Exception ex) { ErrorLog.Error("UdpCensusServer: rearm: {0}", ex.Message); }
        }

        private void PostNotice(string message)
        {
            ServerNoticeHandler handler;
            lock (_sync) { handler = _noticeHandlers; }
            if (handler == null || message == null || message.Length == 0)
                return;
            try { handler(new SimplSharpString(message)); }
            catch (Exception ex) { ErrorLog.Error("UdpCensusServer: notice: {0}", ex.Message); }
        }

        private void OnProgramStatus(eProgramStatusEventType status)
        {
            if (status != eProgramStatusEventType.Stopping)
                return;
            lock (_sync) { _stopping = true; }
            CloseSocket();
        }

        private static bool Send(UDPServer socket, byte[] payload, string address, int port)
        {
            if (socket == null || payload == null || address == null || address.Length == 0)
                return false;
            bool sent = false;
            try
            {
                SocketErrorCodes err = socket.SendData(payload, payload.Length, address, port);
                sent = err == SocketErrorCodes.SOCKET_OK || err == SocketErrorCodes.SOCKET_OPERATION_PENDING;
                if (!sent)
                    ErrorLog.Error("UdpCensusServer: send to {0}:{1} failed ({2})", address, port, err);
            }
            catch (Exception ex)
            {
                ErrorLog.Error("UdpCensusServer: send: {0}", ex.Message);
            }
            AcceptAny(socket);
            return sent;
        }

        private static void AcceptAny(UDPServer socket)
        {
            if (socket == null)
                return;
            try { socket.AddressToAcceptConnectionFrom = "0.0.0.0"; }
            catch (Exception ex) { ErrorLog.Error("UdpCensusServer: accept any: {0}", ex.Message); }
        }

        private static void Disable(UDPServer socket)
        {
            if (socket == null)
                return;
            try { socket.DisableUDPServer(); }
            catch (Exception) { }
        }

        private static void SplitHere(string text, out string mac, out string uid, out string data)
        {
            mac = "";
            uid = "";
            data = "";
            string rest = text.Substring(6);
            int comma1 = rest.IndexOf(',');
            if (comma1 < 0)
            {
                mac = NormalizeMac(rest);
                return;
            }
            mac = NormalizeMac(rest.Substring(0, comma1));
            string after = rest.Substring(comma1 + 1);
            int comma2 = after.IndexOf(',');
            if (comma2 < 0)
            {
                uid = Clean(after, 32);
                return;
            }
            uid = Clean(after.Substring(0, comma2), 32);
            data = Clean(after.Substring(comma2 + 1), 128);
        }

        private static string KeyFor(string uid, string mac, string ip)
        {
            if (uid != null && uid.Length > 0)
                return "U:" + uid;
            if (mac != null && mac.Length > 0 && mac != "00:00:00:00:00:00")
                return "M:" + mac;
            return "I:" + (ip ?? "");
        }

        private static string RowLabel(string uid, string ip)
        {
            string who = uid ?? "";
            string where = ip ?? "";
            if (who.Length == 0)
                return where;
            if (where.Length == 0)
                return who;
            return who + " " + where;
        }

        private static string NormalizeMac(string value)
        {
            string text = Clean(value, 17).Replace(",", "").ToUpper();
            if (text.Length == 12 && IsHex(text))
                return Pair(text, 0) + ":" + Pair(text, 2) + ":" + Pair(text, 4) + ":" + Pair(text, 6) + ":" + Pair(text, 8) + ":" + Pair(text, 10);
            if (text.Length == 17)
            {
                char sep = text[2];
                if ((sep == ':' || sep == '-') && text[5] == sep && text[8] == sep && text[11] == sep && text[14] == sep)
                {
                    string hex = text.Replace(sep.ToString(), "");
                    if (hex.Length == 12 && IsHex(hex))
                        return Pair(hex, 0) + ":" + Pair(hex, 2) + ":" + Pair(hex, 4) + ":" + Pair(hex, 6) + ":" + Pair(hex, 8) + ":" + Pair(hex, 10);
                }
            }
            return text;
        }

        private static string Pair(string hex, int index)
        {
            return hex.Substring(index, 2);
        }

        private static bool IsHex(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool digit = c >= '0' && c <= '9';
                bool upper = c >= 'A' && c <= 'F';
                bool lower = c >= 'a' && c <= 'f';
                if (!digit && !upper && !lower)
                    return false;
            }
            return true;
        }

        private static string Clean(string value, int max)
        {
            if (string.IsNullOrEmpty(value))
                return "";
            int nul = value.IndexOf('\0');
            if (nul >= 0)
                value = value.Substring(0, nul);
            value = value.Trim();
            if (max > 0 && value.Length > max)
                value = value.Substring(0, max);
            return value;
        }

        private static int HundredthsToMs(ushort hundredths, int minMs, int maxMs)
        {
            int ms = hundredths * 10;
            if (ms < minMs)
                return minMs;
            if (ms > maxMs)
                return maxMs;
            return ms;
        }
    }
}
