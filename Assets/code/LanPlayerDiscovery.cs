using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

// LAN discovery uses UDP broadcasts. Match traffic remains on the existing TCP connection.
internal sealed class LanPlayerDiscovery : IDisposable
{
    const int Port = 45832;
    const string Protocol = "BOQ-LAN-1";
    const double ExpirySeconds = 8;
    internal sealed class Player
    {
        public string Id, Name, State, Mode, Address;
        public DateTime Seen;
    }

    readonly object gate = new object();
    readonly Dictionary<string, Player> players = new Dictionary<string, Player>();
    readonly string id = Guid.NewGuid().ToString("N");
    volatile bool running;
    UdpClient socket;
    string name = "", state = "ONLINE", mode = "";
    bool available;

    public bool Available { get { lock (gate) return available; } }

    public void Start()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return;
#else
        if (running) return;
        running = true;
        try
        {
            var thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "Blade LAN discovery" };
            thread.Start();
        }
        catch
        {
            running = false;
        }
#endif
    }

    public void SetPresence(string playerName, string playerState, string matchMode)
    {
        lock (gate)
        {
            name = playerName ?? "";
            state = playerState ?? "ONLINE";
            mode = matchMode ?? "";
        }
    }

    public Player[] Snapshot()
    {
        lock (gate)
        {
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-ExpirySeconds);
            foreach (string key in players.Where(p => p.Value.Seen < cutoff).Select(p => p.Key).ToArray())
                players.Remove(key);
            return players.Values.OrderBy(p => p.State == "HOST" ? 0 : 1)
                .ThenBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray();
        }
    }

    static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value));

    void ReceiveLoop()
    {
        while (running)
        {
            UdpClient udp = null;
            try
            {
                udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.ExclusiveAddressUse = false;
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.EnableBroadcast = true;
                udp.Client.ReceiveTimeout = 250;
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
                lock (gate)
                {
                    if (!running) { udp.Close(); return; }
                    socket = udp;
                    available = true;
                }
                List<IPAddress> targets = BroadcastTargets();
                DateTime nextSend = DateTime.MinValue, nextTargets = DateTime.UtcNow.AddSeconds(30);
                while (running)
                {
                    DateTime now = DateTime.UtcNow;
                    if (now >= nextTargets)
                    {
                        targets = BroadcastTargets();
                        nextTargets = now.AddSeconds(30);
                    }
                    if (now >= nextSend)
                    {
                        string packet;
                        lock (gate)
                            packet = string.IsNullOrWhiteSpace(name) ? null :
                                Protocol + "|" + id + "|" + Encode(name) + "|" + state + "|" + mode;
                        if (packet != null)
                        {
                            byte[] bytes = Encoding.UTF8.GetBytes(packet);
                            foreach (IPAddress target in targets)
                            {
                                try { udp.Send(bytes, bytes.Length, new IPEndPoint(target, Port)); }
                                catch (SocketException) { }
                            }
                        }
                        nextSend = now.AddSeconds(2);
                    }
                    try
                    {
                        IPEndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                        byte[] bytes = udp.Receive(ref sender);
                        if (bytes.Length <= 256) ReceivePacket(bytes, sender.Address);
                    }
                    catch (SocketException ex)
                    {
                        if (ex.SocketErrorCode != SocketError.TimedOut && ex.SocketErrorCode != SocketError.WouldBlock)
                            throw;
                    }
                }
            }
            catch (Exception)
            {
                lock (gate) available = false;
            }
            finally
            {
                if (udp != null) udp.Close();
                lock (gate) { if (socket == udp) socket = null; available = false; }
            }
            for (int i = 0; running && i < 8; i++) Thread.Sleep(250);
        }
    }

    void ReceivePacket(byte[] bytes, IPAddress address)
    {
        try
        {
            string[] parts = Encoding.UTF8.GetString(bytes).Split('|');
            if (parts.Length != 5 || parts[0] != Protocol || parts[1] == id ||
                !Guid.TryParseExact(parts[1], "N", out _) ||
                (parts[3] != "ONLINE" && parts[3] != "HOST" && parts[3] != "BUSY") ||
                (parts[4] != "" && parts[4] != "TIMED" && parts[4] != "QUESTIONS")) return;
            string nickname = Decode(parts[2]);
            if (nickname.Length == 0 || nickname.Length > 12 || nickname.Any(char.IsControl)) return;
            lock (gate)
            {
                if (!players.ContainsKey(parts[1]) && players.Count >= 128) return;
                players[parts[1]] = new Player
                {
                    Id = parts[1], Name = nickname, State = parts[3], Mode = parts[4],
                    Address = address.ToString(), Seen = DateTime.UtcNow
                };
            }
        }
        catch (FormatException) { }
    }

    static List<IPAddress> BroadcastTargets()
    {
        var result = new HashSet<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation info in nic.GetIPProperties().UnicastAddresses)
                {
                    if (info.Address.AddressFamily != AddressFamily.InterNetwork || info.IPv4Mask == null) continue;
                    byte[] ip = info.Address.GetAddressBytes(), mask = info.IPv4Mask.GetAddressBytes();
                    for (int i = 0; i < 4; i++) ip[i] = (byte)(ip[i] | ~mask[i]);
                    result.Add(new IPAddress(ip));
                }
            }
        }
        catch (Exception) { }
        return result.ToList();
    }

    public void Dispose()
    {
        running = false;
        lock (gate)
        {
            available = false;
            players.Clear();
            if (socket != null) { socket.Close(); socket = null; }
        }
    }
}
