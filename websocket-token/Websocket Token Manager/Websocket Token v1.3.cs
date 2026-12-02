// Websocket Token v1.3.cs
using System;
using System.Linq;
using Crestron.SimplSharp;
using Crestron.SimplSharp.Ssh;

namespace WebSocketHandling
{
    public class WebSocketTokenManager
    {
        private string lastToken;
        public string AdminUsername { get; set; }
        public string AdminPassword { get; set; }
        private SshClient sshClient;
        private string _processorIP = null;

        public WebSocketTokenManager()
        {
            // Defaults can be set here if desired, but we'll override via properties.
            AdminUsername = "admin";
            AdminPassword = "";
        }

        public string ProcessorIP
        {
            get
            {
                if (_processorIP == null)
                {
                    _processorIP = CrestronEthernetHelper.GetEthernetParameter(
                        CrestronEthernetHelper.ETHERNET_PARAMETER_TO_GET.GET_CURRENT_IP_ADDRESS,
                        0
                    );
                }
                return _processorIP ?? "0.0.0.0";
            }
        }

        public void Initialize()
        {
            Connect();
            string response = ExecuteCommand("websockettoken");

            if (!IsTokenGenerated(response))
            {
                GenerateToken();
            }
            else
            {
                lastToken = ParseToken(response);
            }
            Disconnect();
        }

        private void Connect()
        {
            try
            {
                sshClient = new SshClient("127.0.0.1", 22, AdminUsername, AdminPassword);
                sshClient.Connect();
            }
            catch (Exception e)
            {
                CrestronConsole.PrintLine("SSH Connection failed: " + e.Message);
            }
        }

        private void Disconnect()
        {
            if (sshClient != null && sshClient.IsConnected)
            {
                sshClient.Disconnect();
            }
        }

        private string ExecuteCommand(string command)
        {
            if (sshClient == null || !sshClient.IsConnected)
            {
                Connect();
            }

            try
            {
                SshCommand cmd = sshClient.CreateCommand(command);
                cmd.Execute();
                return cmd.Result.Trim();
            }
            catch (Exception e)
            {
                CrestronConsole.PrintLine("Command execution failed: " + e.Message);
                return string.Empty;
            }
        }

        private bool IsTokenGenerated(string response)
        {
            if (response.Contains("Token") || (response.Length > 50 && response.All(c => char.IsLetterOrDigit(c))))
            {
                return true;
            }
            return false;
        }

        public string GenerateToken()
        {
            string response = ExecuteCommand("websockettoken generate");
            lastToken = ParseToken(response);
            return lastToken;
        }

        public string GetCurrentToken()
        {
            return ParseToken(ExecuteCommand("websockettoken"));
        }

        public void DeleteToken()
        {
            string response = ExecuteCommand("websockettoken delete");
            if (response.Contains("success") || response.Contains("deleted"))
            {
                lastToken = string.Empty;
            }
        }

        private string ParseToken(string response)
        {
            if (response.Contains(":"))
            {
                int index = response.IndexOf(':');
                if (index >= 0 && index + 1 < response.Length)
                {
                    string postColon = response.Substring(index + 1);
                    // Normalize newlines to '\n' and split
                    string normalized = postColon.Replace("\r\n", "\n").Replace("\r", "\n");
                    string[] lines = normalized.Split('\n');
                    // Remove empty entries
                    lines = lines.Where(l => !string.IsNullOrEmpty(l)).ToArray();
                    if (lines.Length > 0)
                    {
                        return lines[0].Trim();  // Trim any residual spaces/tabs on the token line
                    }
                }
            }
            else if (response.Length > 50)
            {
                // Fallback for raw token responses: apply the same line-splitting logic
                string normalized = response.Replace("\r\n", "\n").Replace("\r", "\n");
                string[] lines = normalized.Split('\n');
                lines = lines.Where(l => !string.IsNullOrEmpty(l)).ToArray();
                if (lines.Length > 0)
                {
                    return lines[0].Trim();
                }
            }
            return string.Empty;
        }

        public int GetUserPageAuthStatus()
        {
            string response = ExecuteCommand("userpageauth");
            if (string.IsNullOrEmpty(response)) return 0;
            return response.Contains("ON") ? 1 : 0;
        }

        public void EnableUserPageAuth()
        {
            ExecuteCommand("userpageauth on");
        }

        public void DisableUserPageAuth()
        {
            ExecuteCommand("userpageauth off");
        }
    }
}