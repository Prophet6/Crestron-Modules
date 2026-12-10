using System;
using System.Text;
using Crestron.SimplSharp;
using Crestron.SimplSharp.CrestronSockets;

namespace UdpCensusClientLib
{
    public delegate void ClientCensusHandler(ushort enabled);
    public delegate void ClientNoticeHandler(SimplSharpString text);

    public class UdpCensusClient
    {
        private const int BufferSize = 512;
        private const int DefaultPort = 50001;

        private readonly object _sync = new object();
        private ClientCensusHandler _censusHandlers;
        private ClientNoticeHandler _noticeHandlers;
        private UDPServer _udp;
        private bool _open;
        private bool _stopping;
        private int _port = DefaultPort;
        private string _mac = "";
        private string _uid = "";
        private string _data = "";
        private string _localIp = "";

        public ClientCensusHandler OnCensus
        {
            get { return null; }
            set
            {
                if (value != null)
                    _censusHandlers = (ClientCensusHandler)Delegate.Combine(_censusHandlers, value);
            }
        }

        public ClientNoticeHandler OnNotice
        {
            get { return null; }
            set
            {
                if (value != null)
                    _noticeHandlers = (ClientNoticeHandler)Delegate.Combine(_noticeHandlers, value);
            }
        }

        public UdpCensusClient()
        {
            CrestronEnvironment.ProgramStatusEventHandler += OnProgramStatus;
        }

        public void Configure(ushort port)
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
            }
            if (reopen)
            {
                CloseSocket();
                OpenSocket();
            }
        }

        public void SetIdentity(string mac, string uid, string data)
        {
            lock (_sync)
            {
                _mac = NormalizeMac(mac);
                _uid = Clean(uid, 32).Replace(",", "");
                _data = Clean(data, 128);
            }
        }

        public void Open()
        {
            OpenSocket();
        }

        public void Close()
        {
            CloseSocket();
            Publish();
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
                    ErrorLog.Error("UdpCensusClient: UDP enable failed ({0})", err);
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
                ErrorLog.Error("UdpCensusClient: UDP enable: {0}", ex.Message);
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
                    catch (Exception ex) { ErrorLog.Error("UdpCensusClient: receive arm: {0}", ex.Message); }
                }
            }
            if (created != null && !_open)
                Disable(created);
            Publish();
        }

        private void CloseSocket()
        {
            UDPServer socket;
            lock (_sync)
            {
                _open = false;
                socket = _udp;
                _udp = null;
            }
            Disable(socket);
        }

        private void OnUdp(UDPServer server, int bytes)
        {
            string from = "";
            int fromPort = 0;
            string text = "";
            bool mine = false;
            lock (_sync)
            {
                mine = server == _udp && _open;
            }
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
                    fromPort = server.IPPortLastMessageReceivedFrom;
                    text = Encoding.ASCII.GetString(server.IncomingDataBuffer, 0, n);
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Error("UdpCensusClient: receive: {0}", ex.Message);
            }
            Rearm(server);
            if (text.Length > 0)
                HandlePacket(text, from, fromPort);
        }

        private void HandlePacket(string raw, string from, int fromPort)
        {
            string text = Clean(raw, 400);
            if (text.Length == 0)
                return;
            int at = text.IndexOf("?POLL", StringComparison.Ordinal);
            if (at > 0)
                text = text.Substring(at);
            if (text != "?POLL" && !text.StartsWith("?POLL", StringComparison.Ordinal))
                return;
            string localIp;
            lock (_sync)
            {
                if (!_open)
                    return;
                localIp = _localIp;
            }
            if (from.Length > 0 && string.Compare(from, localIp, StringComparison.Ordinal) == 0)
                return;
            SendHere(from, fromPort);
        }

        private void SendHere(string to, int toPort)
        {
            UDPServer socket;
            int port;
            byte[] payload;
            lock (_sync)
            {
                if (!_open || _udp == null)
                    return;
                socket = _udp;
                port = toPort > 0 ? toPort : _port;
                payload = Encoding.ASCII.GetBytes("!HERE," + _mac + "," + _uid + "," + _data);
            }
            if (to == null || to.Length == 0)
                return;
            if (Send(socket, payload, to, port))
                PostNotice("UdpCensusClient: answered " + to + ":" + port);
        }

        private void Publish()
        {
            ushort enabled;
            ClientCensusHandler handler;
            lock (_sync)
            {
                enabled = _open ? (ushort)1 : (ushort)0;
                handler = _censusHandlers;
            }
            if (handler == null)
                return;
            try { handler(enabled); }
            catch (Exception ex) { ErrorLog.Error("UdpCensusClient: OnCensus: {0}", ex.Message); }
        }

        private void PostNotice(string message)
        {
            ClientNoticeHandler handler;
            lock (_sync) { handler = _noticeHandlers; }
            if (handler == null || message == null || message.Length == 0)
                return;
            try { handler(new SimplSharpString(message)); }
            catch (Exception ex) { ErrorLog.Error("UdpCensusClient: notice: {0}", ex.Message); }
        }

        private void Rearm(UDPServer server)
        {
            bool arm;
            lock (_sync) { arm = _open && server == _udp; }
            if (!arm)
                return;
            try { server.ReceiveDataAsync(OnUdp); }
            catch (Exception ex) { ErrorLog.Error("UdpCensusClient: rearm: {0}", ex.Message); }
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
                    ErrorLog.Error("UdpCensusClient: send to {0}:{1} failed ({2})", address, port, err);
            }
            catch (Exception ex)
            {
                ErrorLog.Error("UdpCensusClient: send: {0}", ex.Message);
            }
            AcceptAny(socket);
            return sent;
        }

        private static void AcceptAny(UDPServer socket)
        {
            if (socket == null)
                return;
            try { socket.AddressToAcceptConnectionFrom = "0.0.0.0"; }
            catch (Exception ex) { ErrorLog.Error("UdpCensusClient: accept any: {0}", ex.Message); }
        }

        private static void Disable(UDPServer socket)
        {
            if (socket == null)
                return;
            try { socket.DisableUDPServer(); }
            catch (Exception) { }
        }

        private static string NormalizeMac(string value)
        {
            string text = Clean(value, 128).Replace(",", "").ToUpper();
            if (text.Length == 0)
                return "";
            if (text.Length <= 17)
                return LegacyMac(text);

            string embedded = EmbeddedMac(text);
            if (embedded.Length > 0)
                return embedded;
            return text.Substring(0, 17);
        }

        private static string LegacyMac(string text)
        {
            if (text.Length == 12 && IsHex(text))
                return FormatPairs(text);
            if (text.Length == 17)
            {
                char sep = text[2];
                if ((sep == ':' || sep == '-') && text[5] == sep && text[8] == sep && text[11] == sep && text[14] == sep)
                {
                    string hex = text.Replace(sep.ToString(), "");
                    if (hex.Length == 12 && IsHex(hex))
                        return FormatPairs(hex);
                }
            }
            return text;
        }

        private static string EmbeddedMac(string text)
        {
            int i;
            for (i = 0; i + 17 <= text.Length; i++)
            {
                string mac = StrictMac(text.Substring(i, 17));
                if (mac.Length > 0)
                    return mac;
            }
            return FormatPairs(LastHexRun(text, 12));
        }

        private static string StrictMac(string text)
        {
            if (text.Length != 17)
                return "";
            char sep = text[2];
            if ((sep != ':' && sep != '-') || text[5] != sep || text[8] != sep || text[11] != sep || text[14] != sep)
                return "";
            string hex = text.Replace(sep.ToString(), "");
            if (hex.Length == 12 && IsHex(hex))
                return FormatPairs(hex);
            return "";
        }

        private static string LastHexRun(string text, int count)
        {
            string found = "";
            int start = -1;
            int i;
            for (i = 0; i <= text.Length; i++)
            {
                bool hex = i < text.Length && IsHexChar(text[i]);
                if (hex)
                {
                    if (start < 0)
                        start = i;
                }
                else if (start >= 0)
                {
                    if (i - start == count)
                        found = text.Substring(start, count);
                    start = -1;
                }
            }
            return found;
        }

        private static string FormatPairs(string hex)
        {
            if (hex.Length != 12)
                return "";
            return Pair(hex, 0) + ":" + Pair(hex, 2) + ":" + Pair(hex, 4) + ":" + Pair(hex, 6) + ":" + Pair(hex, 8) + ":" + Pair(hex, 10);
        }

        private static string Pair(string hex, int index)
        {
            return hex.Substring(index, 2);
        }

        private static bool IsHex(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (!IsHexChar(text[i]))
                    return false;
            }
            return true;
        }

        private static bool IsHexChar(char c)
        {
            bool digit = c >= '0' && c <= '9';
            bool upper = c >= 'A' && c <= 'F';
            bool lower = c >= 'a' && c <= 'f';
            return digit || upper || lower;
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
    }
}
