using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Linq;
using System.Text.Json;

namespace EuchreServer
{
    public enum PacketType
    {
        Welcome, JoinRoom, GameStart, CardPlayed, TrumpCalled, TrickWinner, ScoreUpdate, Chat,
        Register, Login, LobbyUpdate, AdminListRequest, AdminListResponse, AdminDelete,
        RequestTables, TableList, JoinTable, LeaveTable, Bid, Redeal, GameAborted, Heartbeat,
        RequestResync, ResyncResponse, GameOver, StatUpdate,
        MoveRejected // <--- NEW
    }

    // ... [PlayerStats, StatsManager, ConnectedClient, TrickState, GameTable classes unchanged] ...
    // (Paste the classes from v18.66 here if you aren't copying the full file below)

    // FOR BREVITY: I will include the full file below so you can just copy-paste safely.
    public class PlayerStats { public int GamesWon { get; set; } public int GamesLost { get; set; } public int TotalTricks { get; set; } public int Loners { get; set; } }
    public static class StatsManager
    {
        private static string _folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ServerStats");
        static StatsManager() { if (!Directory.Exists(_folder)) Directory.CreateDirectory(_folder); }
        public static PlayerStats Load(string u) { string p = Path.Combine(_folder, $"{u.ToLower()}.json"); if (File.Exists(p)) try { return JsonSerializer.Deserialize<PlayerStats>(File.ReadAllText(p)); } catch { } return new PlayerStats(); }
        public static void Save(string u, PlayerStats s) { string p = Path.Combine(_folder, $"{u.ToLower()}.json"); try { File.WriteAllText(p, JsonSerializer.Serialize(s)); } catch { } }
    }
    class ConnectedClient { public TcpClient Socket; public NetworkStream Stream; public int PlayerID; public string SessionID; public string Name; public int TableID = -1; public int SeatIndex = -1; public int AvatarID; public DateTime LastHeartbeat; public List<int> Hand = new List<int>(); public PlayerStats Stats = new PlayerStats(); }
    class TrickState { public int[] Cards = new int[4]; public int Count; public int LedSuit = -1; public int LeaderSeat = -1; public TrickState() { Reset(); } public void Reset() { for (int i = 0; i < 4; i++) Cards[i] = -1; Count = 0; LedSuit = -1; LeaderSeat = -1; } }
    class GameTable { public int ID; public int PlayerCount; public ConnectedClient[] Players = new ConnectedClient[4]; public TrickState CurrentTrick = new TrickState(); public int TrumpSuit = -1; public int DealerSeat = -1; public int TurnSeat = -1; public bool IsDiscarding; public int[] TricksWon = new int[2]; public int UpCardId = -1; public int MakerSeat = -1; public bool IsAlone; public int[] GameScore = new int[2]; public GameTable(int id) { ID = id; Reset(); } public void Reset() { PlayerCount = 0; for (int i = 0; i < 4; i++) Players[i] = null; CurrentTrick.Reset(); TrumpSuit = -1; DealerSeat = -1; TurnSeat = -1; IsDiscarding = false; TricksWon[0] = 0; TricksWon[1] = 0; UpCardId = -1; MakerSeat = -1; IsAlone = false; GameScore[0] = 0; GameScore[1] = 0; } }

    class Program
    {
        static TcpListener _server;
        static List<ConnectedClient> _clients = new List<ConnectedClient>();
        static List<GameTable> _tables = new List<GameTable>();
        static int _nextPlayerId = 100;
        static bool _isRunning = true;
        static string _logDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
        static object _logLock = new object();

        static void Main(string[] args)
        {
            Console.Title = "EUCHRE SERVER (SHAKE & BUBBLES)";
            Console.ForegroundColor = ConsoleColor.Cyan;
            if (!Directory.Exists(_logDirectory)) Directory.CreateDirectory(_logDirectory);
            for (int i = 0; i < 20; i++) _tables.Add(new GameTable(i));
            try { _server = new TcpListener(IPAddress.Any, 14242); _server.Start(); Log("SERVER STARTED."); new Thread(AcceptClients) { IsBackground = true }.Start(); new Thread(HeartbeatLoop) { IsBackground = true }.Start(); while (_isRunning) Thread.Sleep(100); } catch (Exception ex) { Log("CRIT:" + ex.Message); }
        }

        // ... [Log, Heartbeat, Accept, HandleClient, Send, EnforceUnique, GetCardName same as v18.66] ...
        static void Log(string m) { Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}"); try { lock (_logLock) { File.AppendAllText(Path.Combine(_logDirectory, DateTime.Now.DayOfWeek + ".txt"), $"[{DateTime.Now:HH:mm:ss}] {m}\n"); } } catch { } }
        static void HeartbeatLoop() { while (_isRunning) { Thread.Sleep(5000); lock (_clients) { foreach (var c in _clients.ToList()) if ((DateTime.Now - c.LastHeartbeat).TotalSeconds > 15) { Log($"TIMEOUT: {c.Name}"); HandleDisconnect(c); } } } }
        static string GetCardName(int id) { if (id < 0 || id > 23) return "UNK"; string[] s = { "H", "D", "C", "S" }; string[] r = { "9", "10", "J", "Q", "K", "A" }; return $"{r[id % 6]}{s[id / 6]}"; }
        static void AcceptClients() { while (_isRunning) { try { TcpClient s = _server.AcceptTcpClient(); var c = new ConnectedClient { Socket = s, Stream = s.GetStream(), PlayerID = _nextPlayerId++, SessionID = Guid.NewGuid().ToString(), LastHeartbeat = DateTime.Now, Name = "Guest" }; lock (_clients) _clients.Add(c); Log($"CONN:{c.SessionID}"); new Thread(() => HandleClient(c)) { IsBackground = true }.Start(); } catch { } } }
        static void HandleClient(ConnectedClient c) { byte[] b = new byte[4]; try { while (c.Socket.Connected) { if (c.Stream.Read(b, 0, 4) == 0) break; int l = BitConverter.ToInt32(b, 0); byte[] d = new byte[l]; int r = 0; while (r < l) r += c.Stream.Read(d, r, l - r); c.LastHeartbeat = DateTime.Now; ProcessPacket(c, d); } } catch { } finally { HandleDisconnect(c); } }
        static void Send(ConnectedClient c, byte[] d) { try { byte[] l = BitConverter.GetBytes(d.Length); lock (c.Stream) { c.Stream.Write(l, 0, 4); c.Stream.Write(d, 0, d.Length); } } catch { } }
        static string EnforceUniqueName(string n, string s) { string f = n; int x = 2; lock (_clients) { while (_clients.Any(c => c.Name == f && c.SessionID != s)) { f = $"{n}_{x++}"; } } return f; }

        static void ProcessPacket(ConnectedClient c, byte[] data)
        {
            using (var ms = new MemoryStream(data)) using (var r = new BinaryReader(ms))
            {
                PacketType type = (PacketType)r.ReadByte();
                switch (type)
                {
                    case PacketType.Heartbeat: break;
                    case PacketType.Login: string em = r.ReadString(); c.Name = EnforceUniqueName(em.Split('@')[0], c.SessionID); c.Stats = StatsManager.Load(c.Name); Log($"{c.Name} LOGGED IN"); SendWelcome(c); break;
                    case PacketType.Register: r.ReadString(); r.ReadString(); c.Name = EnforceUniqueName(r.ReadString(), c.SessionID); c.AvatarID = r.ReadInt32(); c.Stats = new PlayerStats(); StatsManager.Save(c.Name, c.Stats); Log($"{c.Name} REG"); SendWelcome(c); break;
                    case PacketType.RequestTables: SendTableList(c); break;
                    case PacketType.JoinTable: JoinTable(c, r.ReadInt32()); break;
                    case PacketType.LeaveTable: LeaveTable(c); break;
                    case PacketType.Chat: BroadcastChat(c.TableID, c.Name, r.ReadString()); break;
                    case PacketType.Bid: HandleBid(c, data); break;
                    case PacketType.CardPlayed: HandleCardPlayed(c, data); break;
                }
            }
        }

        // [HandleBid same as before]
        static void HandleBid(ConnectedClient c, byte[] data)
        {
            if (c.TableID == -1) return; var t = _tables[c.TableID];
            using (var ms = new MemoryStream(data)) using (var r = new BinaryReader(ms))
            {
                r.ReadByte(); int p = r.ReadInt32(); int a = r.ReadInt32(); int s = r.ReadInt32(); bool al = r.ReadBoolean();
                if (a == 1) { t.TrumpSuit = s; t.MakerSeat = p; t.IsAlone = al; t.IsDiscarding = true; t.TurnSeat = t.DealerSeat; if (t.UpCardId != -1 && t.Players[t.DealerSeat] != null) t.Players[t.DealerSeat].Hand.Add(t.UpCardId); Log($"T{c.TableID}: Ordered Up. Dealer Discard."); }
                else if (a == 2) { t.TrumpSuit = s; t.MakerSeat = p; t.IsAlone = al; t.IsDiscarding = false; t.TurnSeat = (t.DealerSeat + 1) % 4; Log($"T{c.TableID}: Trump Call. Lead: {t.TurnSeat}"); }
                else { t.TurnSeat = (p + 1) % 4; }
            }
            BroadcastToTable(c.TableID, data);
        }

        static void HandleCardPlayed(ConnectedClient c, byte[] data)
        {
            if (c.TableID == -1) return;
            var table = _tables[c.TableID];

            // --- NEW: SEND REJECTION IF OUT OF TURN ---
            if (c.SeatIndex != table.TurnSeat)
            {
                Log($"VIOLATION: {c.Name} played out of turn!");
                // Read the card ID from the packet to send it back
                using (var ms = new MemoryStream(data)) using (var r = new BinaryReader(ms))
                {
                    r.ReadByte(); r.ReadInt32(); int rejectedCardId = r.ReadInt32();

                    // Send Reject Packet
                    using (var rejMs = new MemoryStream()) using (var w = new BinaryWriter(rejMs))
                    {
                        w.Write((byte)PacketType.MoveRejected);
                        w.Write(rejectedCardId);
                        Send(c, rejMs.ToArray());
                    }
                }
                return;
            }
            // ------------------------------------------

            // [Rest of logic same as v18.66]
            using (var ms = new MemoryStream(data)) using (var r = new BinaryReader(ms))
            {
                r.ReadByte(); int pIdx = r.ReadInt32(); int cardId = r.ReadInt32();
                c.Hand.Remove(cardId);
                if (table.IsDiscarding)
                {
                    table.IsDiscarding = false; table.TurnSeat = (table.DealerSeat + 1) % 4; Log($"T{c.TableID}: Dealer Discard."); BroadcastToTable(c.TableID, data); return;
                }
                Log($"T{c.TableID}: {c.Name} played {GetCardName(cardId)}");
                var trick = table.CurrentTrick;
                if (trick.Count == 0)
                {
                    trick.LeaderSeat = pIdx; int rawSuit = cardId / 6; int rank = cardId % 6; int actualSuit = rawSuit;
                    if (table.TrumpSuit != -1 && rank == 2) { if ((table.TrumpSuit == 0 && rawSuit == 1) || (table.TrumpSuit == 1 && rawSuit == 0) || (table.TrumpSuit == 2 && rawSuit == 3) || (table.TrumpSuit == 3 && rawSuit == 2)) actualSuit = table.TrumpSuit; }
                    trick.LedSuit = actualSuit;
                }
                trick.Cards[pIdx] = cardId; trick.Count++; table.TurnSeat = (table.TurnSeat + 1) % 4;
                BroadcastToTable(c.TableID, data);
                if (trick.Count == 4)
                {
                    int w = DetermineTrickWinner(trick, table.TrumpSuit);
                    table.TurnSeat = w; table.TricksWon[w % 2]++; if (table.Players[w] != null) table.Players[w].Stats.TotalTricks++;
                    Log($"T{c.TableID}: Winner Seat {w}. Score {table.TricksWon[0]}-{table.TricksWon[1]}");
                    using (var wMs = new MemoryStream()) using (var wr = new BinaryWriter(wMs)) { wr.Write((byte)PacketType.TrickWinner); wr.Write(w); BroadcastToTable(c.TableID, wMs.ToArray()); }
                    trick.Reset();
                    if (table.TricksWon[0] + table.TricksWon[1] == 5) EndHand(table);
                }
            }
        }

        // [EndHand, DetermineTrickWinner, GetCardValue, SendWelcome, etc. same as v18.66]
        static void EndHand(GameTable t) { Log($"HAND OVER T{t.ID}"); int mt = t.MakerSeat % 2; int dt = (mt + 1) % 2; int tr = t.TricksWon[mt]; int pts = 0; if (tr < 3) { pts = 2; t.GameScore[dt] += 2; } else { pts = (tr == 5) ? (t.IsAlone ? 4 : 2) : 1; t.GameScore[mt] += pts; } BroadcastChat(t.ID, "HOST", $"SCORE: {t.GameScore[0]}-{t.GameScore[1]}"); using (var s = new MemoryStream()) using (var w = new BinaryWriter(s)) { w.Write((byte)PacketType.ScoreUpdate); w.Write(t.GameScore[0]); w.Write(t.GameScore[1]); BroadcastToTable(t.ID, s.ToArray()); } int win = -1; if (t.GameScore[0] >= 10) win = 0; else if (t.GameScore[1] >= 10) win = 1; if (win != -1) { foreach (var p in t.Players) { if (p == null) continue; if (p.SeatIndex % 2 == win) p.Stats.GamesWon++; else p.Stats.GamesLost++; StatsManager.Save(p.Name, p.Stats); using (var st = new MemoryStream()) using (var w = new BinaryWriter(st)) { w.Write((byte)PacketType.StatUpdate); w.Write(p.Stats.GamesWon); w.Write(p.Stats.GamesLost); w.Write(p.Stats.TotalTricks); Send(p, st.ToArray()); } } using (var g = new MemoryStream()) using (var w = new BinaryWriter(g)) { w.Write((byte)PacketType.GameOver); w.Write(win); BroadcastToTable(t.ID, g.ToArray()); } t.GameScore[0] = 0; t.GameScore[1] = 0; } else { StartGame(t.ID, false); } }
        public static int DetermineTrickWinner(TrickState trick, int trump) { int h = -1; int w = trick.LeaderSeat; for (int i = 0; i < 4; i++) { if (trick.Cards[i] == -1) continue; int v = GetCardValue(trick.Cards[i], trump, trick.LedSuit); if (v > h) { h = v; w = i; } } return w; }
        public static int GetCardValue(int c, int t, int l) { int s = c / 6; int r = c % 6; int es = s; bool il = false; if (r == 2) { if (t == 0 && s == 1) il = true; else if (t == 1 && s == 0) il = true; else if (t == 2 && s == 3) il = true; else if (t == 3 && s == 2) il = true; } if (il) es = t; if (es == t && r == 2 && !il) return 1000; if (il) return 900; if (es == t) return 500 + r; if (es == l) return 100 + r; return r; }
        static void SendWelcome(ConnectedClient c) { using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms)) { w.Write((byte)PacketType.Welcome); w.Write(c.PlayerID); w.Write(0); w.Write(c.Name); w.Write(c.AvatarID); w.Write(c.SessionID); Send(c, ms.ToArray()); } }
        static void SendTableList(ConnectedClient c) { using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms)) { w.Write((byte)PacketType.TableList); w.Write(20); for (int i = 0; i < 20; i++) w.Write(_tables[i].PlayerCount); Send(c, ms.ToArray()); } }
        static void JoinTable(ConnectedClient c, int tid) { if (tid < 0 || tid >= 20 || _tables[tid].PlayerCount >= 4) return; LeaveTable(c); var t = _tables[tid]; int fs = -1; for (int i = 0; i < 4; i++) if (t.Players[i] == null) { fs = i; break; } if (fs == -1) return; c.TableID = tid; c.SeatIndex = fs; t.Players[fs] = c; t.PlayerCount++; Log($"{c.Name} Joined T{tid} S{fs}"); using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms)) { w.Write((byte)PacketType.JoinRoom); w.Write(tid); w.Write(c.SeatIndex); w.Write(t.PlayerCount); Send(c, ms.ToArray()); } if (t.PlayerCount == 4) StartGame(tid, true); }
        static void StartGame(int tid, bool isNewGame) { try { var t = _tables[tid]; if (isNewGame || t.DealerSeat == -1) t.DealerSeat = new Random().Next(0, 4); else t.DealerSeat = (t.DealerSeat + 1) % 4; t.TrumpSuit = -1; t.CurrentTrick.Reset(); t.TricksWon[0] = 0; t.TricksWon[1] = 0; t.IsDiscarding = false; t.TurnSeat = (t.DealerSeat + 1) % 4; List<int> cc = new List<int>(); if (isNewGame) { int cs = 0; while (cs < t.DealerSeat) { cc.Add(new Random().Next(0, 24)); cs++; } cc.Add(20); } List<int> d = Enumerable.Range(0, 24).ToList(); Random rng = new Random(); int n = d.Count; while (n > 1) { n--; int k = rng.Next(n + 1); int v = d[k]; d[k] = d[n]; d[n] = v; } t.UpCardId = d[20]; for (int i = 0; i < 4; i++) { var cl = t.Players[i]; if (cl != null) { cl.Hand.Clear(); for (int j = 0; j < 5; j++) cl.Hand.Add(d[i * 5 + j]); } } using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms)) { w.Write((byte)PacketType.GameStart); w.Write(t.DealerSeat); for (int i = 0; i < 4; i++) w.Write(t.Players[i] != null ? t.Players[i].Name : "CPU"); w.Write(cc.Count); foreach (int c in cc) w.Write(c); w.Write(d.Count); foreach (int c in d) w.Write(c); BroadcastToTable(tid, ms.ToArray()); } } catch { } }
        static void LeaveTable(ConnectedClient c) { if (c.TableID != -1) { var t = _tables[c.TableID]; if (t.PlayerCount < 4) { if (c.SeatIndex != -1 && t.Players[c.SeatIndex] == c) { t.Players[c.SeatIndex] = null; t.PlayerCount--; if (t.PlayerCount < 0) t.PlayerCount = 0; using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms)) { w.Write((byte)PacketType.LeaveTable); w.Write(c.SeatIndex); BroadcastToTable(c.TableID, ms.ToArray()); } } } else { Log($"T{c.TableID} ABORT."); for (int i = 0; i < 4; i++) { var p = t.Players[i]; if (p != null) { p.TableID = -1; p.SeatIndex = -1; using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms)) { w.Write((byte)PacketType.LeaveTable); w.Write(c.SeatIndex); Send(p, ms.ToArray()); } } } t.Reset(); } c.TableID = -1; c.SeatIndex = -1; } }
        static void HandleDisconnect(ConnectedClient c) { LeaveTable(c); lock (_clients) _clients.Remove(c); try { c.Socket.Close(); } catch { } }
        static void BroadcastToTable(int tid, byte[] data) { lock (_clients) foreach (var c in _clients) if (c.TableID == tid) Send(c, data); }
        static void BroadcastChat(int tid, string name, string msg) { Log($"CHAT T{tid}: {name}: {msg}"); using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms)) { w.Write((byte)PacketType.Chat); w.Write(name); w.Write(msg); byte[] p = ms.ToArray(); lock (_clients) { foreach (var c in _clients) { if (tid == -1) { if (c.TableID == -1) Send(c, p); } else if (c.TableID == tid) Send(c, p); } } } }
    }
}