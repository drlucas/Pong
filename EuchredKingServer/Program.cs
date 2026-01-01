using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Linq;
using System.Text.Json;
using System.Security.Cryptography;

namespace EuchreServer
{
    public enum PacketType
    {
        Welcome, JoinRoom, GameStart, CardPlayed, TrumpCalled, TrickWinner, ScoreUpdate, Chat,
        Register, Login, LobbyUpdate, AdminListRequest, AdminListResponse, AdminDelete,
        RequestTables, TableList, JoinTable, LeaveTable, Bid, Redeal, GameAborted, Heartbeat,
        RequestResync, ResyncResponse, GameOver, StatUpdate,
        MoveRejected,
        // --- NEW (append only to preserve numeric values) ---
        AuthResult,
        VerifyEmail,
        RequestPasswordReset,
        ResetPasswordConfirm,
        BidRejected // NEW: server can reject illegal bids (e.g., dealer pass under stick-the-dealer)
    }

    public enum AuthNextState
    {
        None = 0,
        VerifyEmail = 1,
        ResetPassword = 2,
        Login = 3,
        Lobby = 4
    }

    public class PlayerStats
    {
        public int GamesWon { get; set; }
        public int GamesLost { get; set; }
        public int TotalTricks { get; set; }
        public int Loners { get; set; }
    }

    public static class StatsManager
    {
        private static string _folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ServerStats");
        static StatsManager()
        {
            if (!Directory.Exists(_folder)) Directory.CreateDirectory(_folder);
        }

        public static PlayerStats Load(string u)
        {
            string p = Path.Combine(_folder, $"{u.ToLower()}.json");
            if (File.Exists(p))
            {
                try { return JsonSerializer.Deserialize<PlayerStats>(File.ReadAllText(p)); }
                catch { }
            }
            return new PlayerStats();
        }

        public static void Save(string u, PlayerStats s)
        {
            string p = Path.Combine(_folder, $"{u.ToLower()}.json");
            try { File.WriteAllText(p, JsonSerializer.Serialize(s)); }
            catch { }
        }
    }

    class ConnectedClient
    {
        public TcpClient Socket;
        public NetworkStream Stream;
        public int PlayerID;
        public string SessionID;
        public string Name;
        public int TableID = -1;
        public int SeatIndex = -1;
        public int AvatarID;
        public DateTime LastHeartbeat;
        public List<int> Hand = new List<int>();
        public PlayerStats Stats = new PlayerStats();
        public string Email = "";
    }

    class TrickState
    {
        public int[] Cards = new int[4];
        public int Count;
        public int LedSuit = -1;
        public int LeaderSeat = -1;

        public TrickState() { Reset(); }

        public void Reset()
        {
            for (int i = 0; i < 4; i++) Cards[i] = -1;
            Count = 0;
            LedSuit = -1;
            LeaderSeat = -1;
        }
    }

    class GameTable
    {
        public int ID;
        public int PlayerCount;
        public ConnectedClient[] Players = new ConnectedClient[4];

        public TrickState CurrentTrick = new TrickState();

        public int TrumpSuit = -1;
        public int DealerSeat = -1;
        public int TurnSeat = -1;

        public bool IsDiscarding;
        public int[] TricksWon = new int[2];
        public int UpCardId = -1;

        public int MakerSeat = -1;
        public bool IsAlone;
        public int[] GameScore = new int[2];

        // Bidding state
        public int BidPhase = 0;      // 1 = round1 (order-up), 2 = round2 (call trump)
        public int PassCount = 0;

        // Table options
        public bool StickTheDealer = true;

        public GameTable(int id) { ID = id; Reset(); }

        public void Reset()
        {
            PlayerCount = 0;
            for (int i = 0; i < 4; i++) Players[i] = null;

            CurrentTrick.Reset();

            TrumpSuit = -1;
            DealerSeat = -1;
            TurnSeat = -1;

            IsDiscarding = false;

            TricksWon[0] = 0;
            TricksWon[1] = 0;

            UpCardId = -1;
            MakerSeat = -1;
            IsAlone = false;

            GameScore[0] = 0;
            GameScore[1] = 0;

            BidPhase = 0;
            PassCount = 0;

            StickTheDealer = true;
        }
    }

    // ---------------- AUTH STORAGE ----------------
    public class UserRecord
    {
        public string Email { get; set; } = "";
        public string Username { get; set; } = ""; // display name
        public int AvatarID { get; set; }
        public bool Verified { get; set; }
        public string PasswordSaltB64 { get; set; } = "";
        public string PasswordHashB64 { get; set; } = "";
        public string VerifySaltB64 { get; set; } = "";
        public string VerifyHashB64 { get; set; } = "";
        public DateTime VerifyExpiresUtc { get; set; } = DateTime.MinValue;
        public string ResetSaltB64 { get; set; } = "";
        public string ResetHashB64 { get; set; } = "";
        public DateTime ResetExpiresUtc { get; set; } = DateTime.MinValue;
    }

    public static class UserStore
    {
        private static readonly string Folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Users");

        static UserStore()
        {
            if (!Directory.Exists(Folder)) Directory.CreateDirectory(Folder);
        }

        private static string EmailKey(string email)
        {
            var lower = (email ?? "").Trim().ToLowerInvariant();
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(lower));
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        private static string PathFor(string email) => Path.Combine(Folder, EmailKey(email) + ".json");

        public static UserRecord Load(string email)
        {
            try
            {
                var p = PathFor(email);
                if (!File.Exists(p)) return null;
                return JsonSerializer.Deserialize<UserRecord>(File.ReadAllText(p));
            }
            catch { return null; }
        }

        public static void Save(UserRecord u)
        {
            try { File.WriteAllText(PathFor(u.Email), JsonSerializer.Serialize(u)); }
            catch { }
        }

        public static bool UsernameExists(string username)
        {
            try
            {
                var target = (username ?? "").Trim();
                if (string.IsNullOrWhiteSpace(target)) return false;

                foreach (var file in Directory.GetFiles(Folder, "*.json"))
                {
                    var u = JsonSerializer.Deserialize<UserRecord>(File.ReadAllText(file));
                    if (u != null && string.Equals(u.Username, target, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }
    }

    public static class AuthUtil
    {
        public static void CreatePasswordHash(string pass, out string saltB64, out string hashB64)
        {
            var salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            using var pbkdf2 = new Rfc2898DeriveBytes(pass, salt, 100_000, HashAlgorithmName.SHA256);
            var hash = pbkdf2.GetBytes(32);
            saltB64 = Convert.ToBase64String(salt);
            hashB64 = Convert.ToBase64String(hash);
        }

        public static bool VerifyPassword(string pass, string saltB64, string hashB64)
        {
            byte[] salt, expected;
            try { salt = Convert.FromBase64String(saltB64); expected = Convert.FromBase64String(hashB64); }
            catch { return false; }

            using var pbkdf2 = new Rfc2898DeriveBytes(pass, salt, 100_000, HashAlgorithmName.SHA256);
            return pbkdf2.GetBytes(32).SequenceEqual(expected);
        }

        public static string Generate6DigitCode()
        {
            var b = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            int v = BitConverter.ToInt32(b, 0) & int.MaxValue;
            return (v % 1_000_000).ToString("D6");
        }

        public static void CreateCodeHash(string code, out string saltB64, out string hashB64)
        {
            var salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            using var sha = SHA256.Create();
            var data = salt.Concat(Encoding.UTF8.GetBytes(code)).ToArray();
            var hash = sha.ComputeHash(data);
            saltB64 = Convert.ToBase64String(salt);
            hashB64 = Convert.ToBase64String(hash);
        }

        public static bool VerifyCode(string code, string saltB64, string hashB64)
        {
            byte[] salt, expected;
            try { salt = Convert.FromBase64String(saltB64); expected = Convert.FromBase64String(hashB64); }
            catch { return false; }

            using var sha = SHA256.Create();
            var data = salt.Concat(Encoding.UTF8.GetBytes(code)).ToArray();
            var actual = sha.ComputeHash(data);
            return actual.SequenceEqual(expected);
        }
    }

    class Program
    {
        static TcpListener _server;
        static List<ConnectedClient> _clients = new List<ConnectedClient>();
        static List<GameTable> _tables = new List<GameTable>();
        static int _nextPlayerId = 100;
        static bool _isRunning = true;

        static string _logDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
        static object _logLock = new object();

        static readonly Random _rng = new Random();

        static void Main(string[] args)
        {
            Console.Title = "EUCHRE SERVER (AUTH + TABLE OPTIONS + AUTHORITATIVE BIDS)";
            Console.ForegroundColor = ConsoleColor.Cyan;

            if (!Directory.Exists(_logDirectory)) Directory.CreateDirectory(_logDirectory);
            for (int i = 0; i < 20; i++) _tables.Add(new GameTable(i));

            try
            {
                _server = new TcpListener(IPAddress.Any, 14242);
                _server.Start();
                Log("SERVER STARTED.");

                new Thread(AcceptClients) { IsBackground = true }.Start();
                new Thread(HeartbeatLoop) { IsBackground = true }.Start();

                while (_isRunning) Thread.Sleep(100);
            }
            catch (Exception ex)
            {
                Log("CRIT: " + ex.Message);
            }
        }

        static void Log(string m)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}");
            try
            {
                lock (_logLock)
                {
                    File.AppendAllText(
                        Path.Combine(_logDirectory, DateTime.Now.DayOfWeek + ".txt"),
                        $"[{DateTime.Now:HH:mm:ss}] {m}\n");
                }
            }
            catch { }
        }

        static void HeartbeatLoop()
        {
            while (_isRunning)
            {
                Thread.Sleep(5000);
                lock (_clients)
                {
                    foreach (var c in _clients.ToList())
                    {
                        if ((DateTime.Now - c.LastHeartbeat).TotalSeconds > 15)
                        {
                            Log($"TIMEOUT: {c.Name}");
                            HandleDisconnect(c);
                        }
                    }
                }
            }
        }

        static int ReadExact(NetworkStream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0) return total;
                total += read;
            }
            return total;
        }

        static void AcceptClients()
        {
            while (_isRunning)
            {
                try
                {
                    TcpClient s = _server.AcceptTcpClient();
                    var c = new ConnectedClient
                    {
                        Socket = s,
                        Stream = s.GetStream(),
                        PlayerID = _nextPlayerId++,
                        SessionID = Guid.NewGuid().ToString(),
                        LastHeartbeat = DateTime.Now,
                        Name = "Guest"
                    };

                    lock (_clients) _clients.Add(c);
                    Log($"CONN: {c.SessionID}");

                    new Thread(() => HandleClient(c)) { IsBackground = true }.Start();
                }
                catch { }
            }
        }

        static void HandleClient(ConnectedClient c)
        {
            byte[] lenBuf = new byte[4];
            try
            {
                while (c.Socket.Connected)
                {
                    int gotLen = ReadExact(c.Stream, lenBuf, 0, 4);
                    if (gotLen < 4) break;

                    int length = BitConverter.ToInt32(lenBuf, 0);
                    if (length <= 0 || length > 1024 * 1024)
                    {
                        Log($"BAD LENGTH {length} from {c.SessionID}");
                        break;
                    }

                    byte[] data = new byte[length];
                    int gotBody = ReadExact(c.Stream, data, 0, length);
                    if (gotBody < length) break;

                    c.LastHeartbeat = DateTime.Now;
                    ProcessPacket(c, data);
                }
            }
            catch (Exception ex)
            {
                Log($"CLIENT ERR {c.SessionID}: {ex.Message}");
            }
            finally
            {
                HandleDisconnect(c);
            }
        }

        static void Send(ConnectedClient c, byte[] d)
        {
            try
            {
                byte[] l = BitConverter.GetBytes(d.Length);
                lock (c.Stream)
                {
                    c.Stream.Write(l, 0, 4);
                    c.Stream.Write(d, 0, d.Length);
                }
            }
            catch { }
        }

        static void SendAuthResult(ConnectedClient c, bool ok, AuthNextState next, string message)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write((byte)PacketType.AuthResult);
            w.Write(ok);
            w.Write((int)next);
            w.Write(message ?? "");
            Send(c, ms.ToArray());
        }

        static void SendBidRejected(ConnectedClient c, string message)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write((byte)PacketType.BidRejected);
            w.Write(message ?? "Bid rejected.");
            Send(c, ms.ToArray());
        }

        static void SendMoveRejected(ConnectedClient c, int cardId)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write((byte)PacketType.MoveRejected);
            w.Write(cardId);
            Send(c, ms.ToArray());
        }

        static string EnforceUniqueName(string n, string sessionId)
        {
            string f = n;
            int x = 2;
            lock (_clients)
            {
                while (_clients.Any(c => c.Name == f && c.SessionID != sessionId))
                    f = $"{n}_{x++}";
            }
            return f;
        }

        static void SendWelcome(ConnectedClient c)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.Welcome);
                w.Write(c.PlayerID);
                w.Write(0);
                w.Write(c.Name);
                w.Write(c.AvatarID);
                w.Write(c.SessionID);
                Send(c, ms.ToArray());
            }
        }

        static void ProcessPacket(ConnectedClient c, byte[] data)
        {
            using (var ms = new MemoryStream(data))
            using (var r = new BinaryReader(ms))
            {
                PacketType type = (PacketType)r.ReadByte();
                switch (type)
                {
                    case PacketType.Heartbeat:
                        break;

                    // ---------------- AUTH ----------------
                    case PacketType.Register:
                        {
                            string email = r.ReadString();
                            string pass = r.ReadString();
                            string username = r.ReadString();
                            int avatar = r.ReadInt32();

                            email = (email ?? "").Trim();
                            username = (username ?? "").Trim();

                            if (string.IsNullOrWhiteSpace(email) || !email.Contains("@"))
                            { SendAuthResult(c, false, AuthNextState.Login, "Enter a valid email."); break; }

                            if (string.IsNullOrWhiteSpace(username) || username.Length < 3)
                            { SendAuthResult(c, false, AuthNextState.Login, "Display name must be 3+ chars."); break; }

                            if (string.IsNullOrWhiteSpace(pass) || pass.Length < 6)
                            { SendAuthResult(c, false, AuthNextState.Login, "Password must be 6+ chars."); break; }

                            if (UserStore.Load(email) != null)
                            { SendAuthResult(c, false, AuthNextState.Login, "Email already registered."); break; }

                            if (UserStore.UsernameExists(username))
                            { SendAuthResult(c, false, AuthNextState.Login, "Display name already taken."); break; }

                            AuthUtil.CreatePasswordHash(pass, out var saltB64, out var hashB64);

                            var code = AuthUtil.Generate6DigitCode();
                            AuthUtil.CreateCodeHash(code, out var vsalt, out var vhash);

                            var u = new UserRecord
                            {
                                Email = email,
                                Username = username,
                                AvatarID = avatar,
                                Verified = false,
                                PasswordSaltB64 = saltB64,
                                PasswordHashB64 = hashB64,
                                VerifySaltB64 = vsalt,
                                VerifyHashB64 = vhash,
                                VerifyExpiresUtc = DateTime.UtcNow.AddMinutes(15)
                            };

                            UserStore.Save(u);

                            Log($"VERIFY CODE for {email} : {code}");
                            SendAuthResult(c, true, AuthNextState.VerifyEmail,
                                "Registration created. Enter your 6-digit code (dev: see server console)."
                            );
                            break;
                        }

                    case PacketType.VerifyEmail:
                        {
                            string email = r.ReadString();
                            string code = r.ReadString();

                            var u = UserStore.Load(email);
                            if (u == null)
                            { SendAuthResult(c, false, AuthNextState.VerifyEmail, "No account for that email."); break; }

                            if (!u.Verified)
                            {
                                if (DateTime.UtcNow > u.VerifyExpiresUtc)
                                { SendAuthResult(c, false, AuthNextState.VerifyEmail, "Code expired."); break; }

                                if (!AuthUtil.VerifyCode(code, u.VerifySaltB64, u.VerifyHashB64))
                                { SendAuthResult(c, false, AuthNextState.VerifyEmail, "Invalid code."); break; }

                                u.Verified = true;
                                u.VerifySaltB64 = "";
                                u.VerifyHashB64 = "";
                                u.VerifyExpiresUtc = DateTime.MinValue;
                                UserStore.Save(u);

                                Log($"EMAIL VERIFIED: {email}");
                            }

                            c.Email = u.Email;
                            c.AvatarID = u.AvatarID;
                            c.Name = EnforceUniqueName(u.Username, c.SessionID);
                            c.Stats = StatsManager.Load(c.Name);

                            SendAuthResult(c, true, AuthNextState.Lobby, "Email verified. Logging in...");
                            SendWelcome(c);
                            break;
                        }

                    case PacketType.Login:
                        {
                            string email = r.ReadString();
                            string pass = r.ReadString();

                            var u = UserStore.Load(email);
                            if (u == null || !AuthUtil.VerifyPassword(pass, u.PasswordSaltB64, u.PasswordHashB64))
                            { SendAuthResult(c, false, AuthNextState.Login, "Invalid email or password."); break; }

                            if (!u.Verified)
                            { SendAuthResult(c, false, AuthNextState.VerifyEmail, "Email not verified. Please verify."); break; }

                            c.Email = u.Email;
                            c.AvatarID = u.AvatarID;
                            c.Name = EnforceUniqueName(u.Username, c.SessionID);
                            c.Stats = StatsManager.Load(c.Name);

                            Log($"{c.Name} LOGGED IN");
                            SendAuthResult(c, true, AuthNextState.Lobby, "Login successful.");
                            SendWelcome(c);
                            break;
                        }

                    case PacketType.RequestPasswordReset:
                        {
                            string email = r.ReadString();
                            var u = UserStore.Load(email);

                            SendAuthResult(c, true, AuthNextState.ResetPassword,
                                "If the email exists, a reset code was generated (dev: see server console)."
                            );

                            if (u == null) break;

                            var code = AuthUtil.Generate6DigitCode();
                            AuthUtil.CreateCodeHash(code, out var rsalt, out var rhash);

                            u.ResetSaltB64 = rsalt;
                            u.ResetHashB64 = rhash;
                            u.ResetExpiresUtc = DateTime.UtcNow.AddMinutes(15);
                            UserStore.Save(u);

                            Log($"RESET CODE for {email} : {code}");
                            break;
                        }

                    case PacketType.ResetPasswordConfirm:
                        {
                            string email = r.ReadString();
                            string code = r.ReadString();
                            string newPass = r.ReadString();

                            var u = UserStore.Load(email);
                            if (u == null)
                            { SendAuthResult(c, false, AuthNextState.ResetPassword, "Invalid reset request."); break; }

                            if (DateTime.UtcNow > u.ResetExpiresUtc)
                            { SendAuthResult(c, false, AuthNextState.ResetPassword, "Reset code expired."); break; }

                            if (!AuthUtil.VerifyCode(code, u.ResetSaltB64, u.ResetHashB64))
                            { SendAuthResult(c, false, AuthNextState.ResetPassword, "Invalid reset code."); break; }

                            if (string.IsNullOrWhiteSpace(newPass) || newPass.Length < 6)
                            { SendAuthResult(c, false, AuthNextState.ResetPassword, "New password must be 6+ chars."); break; }

                            AuthUtil.CreatePasswordHash(newPass, out var saltB64, out var hashB64);

                            u.PasswordSaltB64 = saltB64;
                            u.PasswordHashB64 = hashB64;
                            u.ResetSaltB64 = "";
                            u.ResetHashB64 = "";
                            u.ResetExpiresUtc = DateTime.MinValue;

                            UserStore.Save(u);
                            SendAuthResult(c, true, AuthNextState.Login, "Password updated. You can now log in.");
                            break;
                        }

                    // ---------------- GAME ----------------
                    case PacketType.RequestTables:
                        SendTableList(c);
                        break;
                    case PacketType.JoinTable:
                        JoinTable(c, r.ReadInt32());
                        break;
                    case PacketType.LeaveTable:
                        LeaveTable(c);
                        break;
                    case PacketType.Chat:
                        BroadcastChat(c.TableID, c.Name, r.ReadString());
                        break;
                    case PacketType.Bid:
                        HandleBid(c, data);
                        break;
                    case PacketType.CardPlayed:
                        HandleCardPlayed(c, data);
                        break;
                    case PacketType.Redeal:
                        if (c.TableID != -1) StartGame(c.TableID, false);
                        break;
                    case PacketType.RequestResync:
                        SendResync(c);
                        break;
                }
            }
        }

        static void SendTableList(ConnectedClient c)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.TableList);
                w.Write(20);
                for (int i = 0; i < 20; i++) w.Write(_tables[i].PlayerCount);
                Send(c, ms.ToArray());
            }
        }

        static void JoinTable(ConnectedClient c, int tid)
        {
            if (tid < 0 || tid >= 20 || _tables[tid].PlayerCount >= 4) return;

            LeaveTable(c);

            var t = _tables[tid];
            int fs = -1;
            for (int i = 0; i < 4; i++) if (t.Players[i] == null) { fs = i; break; }
            if (fs == -1) return;

            c.TableID = tid;
            c.SeatIndex = fs;
            t.Players[fs] = c;
            t.PlayerCount++;

            Log($"{c.Name} Joined T{tid} S{fs}");

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.JoinRoom);
                w.Write(tid);
                w.Write(c.SeatIndex);
                w.Write(t.PlayerCount);
                Send(c, ms.ToArray());
            }

            if (t.PlayerCount == 4) StartGame(tid, true);
        }

        static void StartGame(int tid, bool isNewGame)
        {
            try
            {
                var t = _tables[tid];

                if (isNewGame || t.DealerSeat == -1) t.DealerSeat = _rng.Next(0, 4);
                else t.DealerSeat = (t.DealerSeat + 1) % 4;

                // Reset hand state
                t.TrumpSuit = -1;
                t.CurrentTrick.Reset();
                t.TricksWon[0] = 0;
                t.TricksWon[1] = 0;
                t.IsDiscarding = false;

                t.MakerSeat = -1;
                t.IsAlone = false;

                // bidding state
                t.BidPhase = 1;
                t.PassCount = 0;
                t.TurnSeat = (t.DealerSeat + 1) % 4;

                // shuffle deck
                List<int> d = Enumerable.Range(0, 24).ToList();
                int n = d.Count;
                while (n > 1)
                {
                    n--;
                    int k = _rng.Next(n + 1);
                    int v = d[k];
                    d[k] = d[n];
                    d[n] = v;
                }

                t.UpCardId = d[20];

                // deal
                for (int i = 0; i < 4; i++)
                {
                    var cl = t.Players[i];
                    if (cl != null)
                    {
                        cl.Hand.Clear();
                        for (int j = 0; j < 5; j++) cl.Hand.Add(d[i * 5 + j]);
                    }
                }

                using (var ms = new MemoryStream())
                using (var w = new BinaryWriter(ms))
                {
                    w.Write((byte)PacketType.GameStart);
                    w.Write(t.DealerSeat);
                    for (int i = 0; i < 4; i++) w.Write(t.Players[i] != null ? t.Players[i].Name : "CPU");

                    w.Write(0); // cut list count

                    w.Write(d.Count);
                    foreach (int c in d) w.Write(c);

                    // appended table option
                    w.Write(t.StickTheDealer);

                    BroadcastToTable(tid, ms.ToArray());
                }

                BroadcastChat(tid, "HOST", $"NEW HAND. Dealer seat {t.DealerSeat + 1}. Stick-the-dealer: {(t.StickTheDealer ? "ON" : "OFF")}");
            }
            catch (Exception ex)
            {
                Log($"StartGame ERROR: {ex.Message}");
            }
        }

        static void LeaveTable(ConnectedClient c)
        {
            if (c.TableID != -1)
            {
                var t = _tables[c.TableID];

                if (t.PlayerCount < 4)
                {
                    if (c.SeatIndex != -1 && t.Players[c.SeatIndex] == c)
                    {
                        t.Players[c.SeatIndex] = null;
                        t.PlayerCount--;
                        if (t.PlayerCount < 0) t.PlayerCount = 0;

                        using (var ms = new MemoryStream())
                        using (var w = new BinaryWriter(ms))
                        {
                            w.Write((byte)PacketType.LeaveTable);
                            w.Write(c.SeatIndex);
                            BroadcastToTable(c.TableID, ms.ToArray());
                        }
                    }
                }
                else
                {
                    Log($"T{c.TableID} ABORT.");
                    for (int i = 0; i < 4; i++)
                    {
                        var p = t.Players[i];
                        if (p != null)
                        {
                            p.TableID = -1;
                            p.SeatIndex = -1;

                            using (var ms = new MemoryStream())
                            using (var w = new BinaryWriter(ms))
                            {
                                w.Write((byte)PacketType.LeaveTable);
                                w.Write(c.SeatIndex);
                                Send(p, ms.ToArray());
                            }
                        }
                    }
                    t.Reset();
                }

                c.TableID = -1;
                c.SeatIndex = -1;
            }
        }

        // ---------------- BIDDING (SERVER AUTHORITATIVE) ----------------
        static void HandleBid(ConnectedClient c, byte[] data)
        {
            if (c.TableID == -1) return;
            var t = _tables[c.TableID];

            int p, action, suit;
            bool alone;

            using (var ms = new MemoryStream(data))
            using (var r = new BinaryReader(ms))
            {
                r.ReadByte();
                p = r.ReadInt32();
                action = r.ReadInt32(); // 0 pass, 1 order-up, 2 call trump
                suit = r.ReadInt32();
                alone = r.ReadBoolean();
            }

            // Anti-spoof + turn enforcement
            if (c.SeatIndex != p)
            {
                Log($"BID SPOOF? {c.Name} claims seat {p} but is seat {c.SeatIndex}");
                SendBidRejected(c, "Bid rejected (seat mismatch). ");
                SendResync(c);
                return;
            }

            if (c.SeatIndex != t.TurnSeat)
            {
                Log($"BID OUT OF TURN: {c.Name} seat {c.SeatIndex} but turn is {t.TurnSeat}");
                SendBidRejected(c, "Not your turn.");
                SendResync(c);
                return;
            }

            if (t.BidPhase != 1 && t.BidPhase != 2)
            {
                SendBidRejected(c, "Bidding is not active.");
                SendResync(c);
                return;
            }

            int upSuit = (t.UpCardId >= 0) ? (t.UpCardId / 6) : -1;

            if (t.BidPhase == 1)
            {
                if (action == 1)
                {
                    if (suit != upSuit)
                    {
                        SendBidRejected(c, "Order-up suit must match the upcard.");
                        SendResync(c);
                        return;
                    }

                    t.TrumpSuit = suit;
                    t.MakerSeat = p;
                    t.IsAlone = alone;
                    t.IsDiscarding = true;
                    t.BidPhase = 0;
                    t.PassCount = 0;

                    t.TurnSeat = t.DealerSeat;
                    if (t.UpCardId != -1 && t.Players[t.DealerSeat] != null)
                        t.Players[t.DealerSeat].Hand.Add(t.UpCardId);

                    Log($"T{c.TableID}: ORDER UP. Maker {p}, Alone={alone}. Dealer must discard.");
                    BroadcastToTable(c.TableID, data);
                    return;
                }
                else if (action == 0)
                {
                    t.PassCount++;
                    t.TurnSeat = (t.TurnSeat + 1) % 4;

                    if (t.PassCount >= 4)
                    {
                        t.BidPhase = 2;
                        t.PassCount = 0;
                        t.TurnSeat = (t.DealerSeat + 1) % 4;
                        BroadcastChat(c.TableID, "HOST", "ALL PASSED. ROUND 2: CALL TRUMP (NOT UP-SUIT).");
                    }

                    BroadcastToTable(c.TableID, data);
                    return;
                }
                else
                {
                    SendBidRejected(c, "You can only Order Up or Pass in round 1.");
                    SendResync(c);
                    return;
                }
            }
            else
            {
                if (action == 2)
                {
                    if (suit == upSuit)
                    {
                        SendBidRejected(c, "In round 2 you must call a different suit than the upcard.");
                        SendResync(c);
                        return;
                    }

                    t.TrumpSuit = suit;
                    t.MakerSeat = p;
                    t.IsAlone = false;
                    t.IsDiscarding = false;
                    t.BidPhase = 0;
                    t.PassCount = 0;

                    t.TurnSeat = (t.DealerSeat + 1) % 4;

                    Log($"T{c.TableID}: CALL TRUMP {suit}. Maker {p}. Lead {t.TurnSeat}");
                    BroadcastToTable(c.TableID, data);
                    return;
                }
                else if (action == 0)
                {
                    bool dealerTryingToPass = (p == t.DealerSeat);

                    if (dealerTryingToPass && t.StickTheDealer)
                    {
                        SendBidRejected(c, "Stick-the-dealer is ON. Dealer must call trump.");
                        BroadcastChat(c.TableID, "HOST", "Stick-the-dealer: dealer must call trump.");
                        SendResync(c);
                        return;
                    }

                    t.PassCount++;
                    t.TurnSeat = (t.TurnSeat + 1) % 4;

                    if (t.PassCount >= 4)
                    {
                        BroadcastChat(c.TableID, "HOST", "ALL PASSED. REDEAL.");
                        StartGame(c.TableID, false);
                        return;
                    }

                    BroadcastToTable(c.TableID, data);
                    return;
                }
                else
                {
                    SendBidRejected(c, "Order Up is only allowed in round 1.");
                    SendResync(c);
                    return;
                }
            }
        }

        // ---------------- CARD PLAY (AUTHORITATIVE) ----------------
        static void HandleCardPlayed(ConnectedClient c, byte[] data)
        {
            if (c.TableID == -1) return;
            var table = _tables[c.TableID];

            int pIdx, cardId;
            using (var ms = new MemoryStream(data))
            using (var r = new BinaryReader(ms))
            {
                r.ReadByte();
                pIdx = r.ReadInt32();
                cardId = r.ReadInt32();
            }

            if (pIdx != c.SeatIndex)
            {
                Log($"SPOOF? {c.Name} claims seat {pIdx} but is seat {c.SeatIndex}");
                SendMoveRejected(c, cardId);
                SendResync(c);
                return;
            }

            if (c.SeatIndex != table.TurnSeat)
            {
                Log($"VIOLATION: {c.Name} played out of turn!");
                SendMoveRejected(c, cardId);
                SendResync(c);
                return;
            }

            if (!c.Hand.Contains(cardId))
            {
                Log($"VIOLATION: {c.Name} tried card not in hand: {GetCardName(cardId)}");
                SendMoveRejected(c, cardId);
                SendResync(c);
                return;
            }

            if (table.IsDiscarding)
            {
                if (c.SeatIndex != table.DealerSeat)
                {
                    Log($"VIOLATION: {c.Name} tried to discard but is not dealer.");
                    SendMoveRejected(c, cardId);
                    SendResync(c);
                    return;
                }

                c.Hand.Remove(cardId);
                table.IsDiscarding = false;
                table.UpCardId = -1;
                table.TurnSeat = (table.DealerSeat + 1) % 4;

                Log($"T{c.TableID}: Dealer {c.Name} discarded {GetCardName(cardId)}");
                BroadcastToTable(c.TableID, data);
                return;
            }

            var trick = table.CurrentTrick;
            int limit = table.IsAlone ? 3 : 4;

            if (trick.Count > 0)
            {
                int led = trick.LedSuit;
                bool hasLed = c.Hand.Any(h => GetActualSuit(h, table.TrumpSuit) == led);
                int actualSuit = GetActualSuit(cardId, table.TrumpSuit);

                if (hasLed && actualSuit != led)
                {
                    Log($"VIOLATION: {c.Name} failed follow-suit. Led={led}, played={actualSuit}");
                    SendMoveRejected(c, cardId);
                    SendResync(c);
                    return;
                }
            }

            c.Hand.Remove(cardId);

            if (trick.Count == 0)
            {
                trick.LeaderSeat = c.SeatIndex;
                trick.LedSuit = GetActualSuit(cardId, table.TrumpSuit);
            }

            trick.Cards[c.SeatIndex] = cardId;
            trick.Count++;

            Log($"T{c.TableID}: {c.Name} played {GetCardName(cardId)} (trick {trick.Count}/{limit})");

            if (trick.Count < limit)
            {
                table.TurnSeat = NextSeat(table, table.TurnSeat);
            }

            BroadcastToTable(c.TableID, data);

            if (trick.Count == limit)
            {
                int winner = DetermineTrickWinner(trick, table.TrumpSuit);

                table.TurnSeat = winner;
                table.TricksWon[winner % 2]++;

                if (table.Players[winner] != null)
                    table.Players[winner].Stats.TotalTricks++;

                Log($"T{c.TableID}: Trick winner seat {winner}. Tricks {table.TricksWon[0]}-{table.TricksWon[1]}");

                using (var wMs = new MemoryStream())
                using (var wr = new BinaryWriter(wMs))
                {
                    wr.Write((byte)PacketType.TrickWinner);
                    wr.Write(winner);
                    BroadcastToTable(c.TableID, wMs.ToArray());
                }

                trick.Reset();

                if (table.TricksWon[0] + table.TricksWon[1] == 5)
                    EndHand(table);
            }
        }

        // ---------------- RESYNC ----------------
        static void SendResync(ConnectedClient c)
        {
            if (c.TableID == -1) return;
            var t = _tables[c.TableID];

            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write((byte)PacketType.ResyncResponse);
            w.Write(t.TurnSeat);
            Send(c, ms.ToArray());
        }

        // ---------------- CARD HELPERS ----------------
        static string GetCardName(int id)
        {
            if (id < 0 || id > 23) return "UNK";
            string[] s = { "H", "D", "C", "S" };
            string[] r = { "9", "10", "J", "Q", "K", "A" };
            return $"{r[id % 6]}{s[id / 6]}";
        }

        static int GetActualSuit(int cardId, int trumpSuit)
        {
            int rawSuit = cardId / 6;
            int rankIdx = cardId % 6; // J == 2
            int actual = rawSuit;

            if (trumpSuit != -1 && rankIdx == 2)
            {
                bool isLeft =
                    (trumpSuit == 0 && rawSuit == 1) || (trumpSuit == 1 && rawSuit == 0) ||
                    (trumpSuit == 2 && rawSuit == 3) || (trumpSuit == 3 && rawSuit == 2);
                if (isLeft) actual = trumpSuit;
            }
            return actual;
        }

        static int NextSeat(GameTable t, int current)
        {
            int next = (current + 1) % 4;
            if (t.IsAlone)
            {
                int sitOut = (t.MakerSeat + 2) % 4;
                if (next == sitOut) next = (next + 1) % 4;
            }
            return next;
        }

        public static int DetermineTrickWinner(TrickState trick, int trump)
        {
            int best = -1;
            int winner = trick.LeaderSeat;

            for (int i = 0; i < 4; i++)
            {
                if (trick.Cards[i] == -1) continue;
                int v = GetCardValue(trick.Cards[i], trump, trick.LedSuit);
                if (v > best)
                {
                    best = v;
                    winner = i;
                }
            }
            return winner;
        }

        public static int GetCardValue(int c, int trump, int ledSuit)
        {
            int suit = c / 6;
            int rank = c % 6;

            bool isLeft = false;
            if (rank == 2 && trump != -1)
            {
                if (trump == 0 && suit == 1) isLeft = true;
                else if (trump == 1 && suit == 0) isLeft = true;
                else if (trump == 2 && suit == 3) isLeft = true;
                else if (trump == 3 && suit == 2) isLeft = true;
            }

            int effectiveSuit = isLeft ? trump : suit;

            if (effectiveSuit == trump && rank == 2 && !isLeft) return 1000;
            if (isLeft) return 900;
            if (effectiveSuit == trump) return 500 + rank;
            if (effectiveSuit == ledSuit) return 100 + rank;
            return rank;
        }

        static void EndHand(GameTable t)
        {
            Log($"HAND OVER T{t.ID}");

            int makerTeam = t.MakerSeat % 2;
            int defTeam = (makerTeam + 1) % 2;
            int makerTricks = t.TricksWon[makerTeam];

            int pts;
            if (makerTricks < 3)
            {
                pts = 2;
                t.GameScore[defTeam] += 2;
            }
            else
            {
                if (makerTricks == 5)
                    pts = t.IsAlone ? 4 : 2;
                else
                    pts = 1;

                t.GameScore[makerTeam] += pts;
            }

            BroadcastChat(t.ID, "HOST", $"SCORE: {t.GameScore[0]}-{t.GameScore[1]}");

            using (var s = new MemoryStream())
            using (var w = new BinaryWriter(s))
            {
                w.Write((byte)PacketType.ScoreUpdate);
                w.Write(t.GameScore[0]);
                w.Write(t.GameScore[1]);
                BroadcastToTable(t.ID, s.ToArray());
            }

            int win = -1;
            if (t.GameScore[0] >= 10) win = 0;
            else if (t.GameScore[1] >= 10) win = 1;

            if (win != -1)
            {
                foreach (var p in t.Players)
                {
                    if (p == null) continue;
                    if (p.SeatIndex % 2 == win) p.Stats.GamesWon++;
                    else p.Stats.GamesLost++;

                    StatsManager.Save(p.Name, p.Stats);

                    using var st = new MemoryStream();
                    using var w = new BinaryWriter(st);
                    w.Write((byte)PacketType.StatUpdate);
                    w.Write(p.Stats.GamesWon);
                    w.Write(p.Stats.GamesLost);
                    w.Write(p.Stats.TotalTricks);
                    Send(p, st.ToArray());
                }

                using (var g = new MemoryStream())
                using (var w = new BinaryWriter(g))
                {
                    w.Write((byte)PacketType.GameOver);
                    w.Write(win);
                    BroadcastToTable(t.ID, g.ToArray());
                }

                t.GameScore[0] = 0;
                t.GameScore[1] = 0;
            }
            else
            {
                StartGame(t.ID, false);
            }
        }

        static void HandleDisconnect(ConnectedClient c)
        {
            LeaveTable(c);
            lock (_clients) _clients.Remove(c);
            try { c.Socket.Close(); } catch { }
        }

        static void BroadcastToTable(int tid, byte[] data)
        {
            lock (_clients)
                foreach (var c in _clients)
                    if (c.TableID == tid) Send(c, data);
        }

        static void BroadcastChat(int tid, string name, string msg)
        {
            Log($"CHAT T{tid}: {name}: {msg}");
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.Chat);
                w.Write(name);
                w.Write(msg);
                byte[] p = ms.ToArray();
                lock (_clients)
                {
                    foreach (var c in _clients)
                    {
                        if (tid == -1)
                        {
                            if (c.TableID == -1) Send(c, p);
                        }
                        else if (c.TableID == tid)
                        {
                            Send(c, p);
                        }
                    }
                }
            }
        }
    }
}
