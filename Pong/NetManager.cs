using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace EuchreSloshfest26
{
    public enum PacketType
    {
        Welcome, JoinRoom, GameStart, CardPlayed, TrumpCalled, TrickWinner, ScoreUpdate, Chat,
        Register, Login, LobbyUpdate, AdminListRequest, AdminListResponse, AdminDelete,
        RequestTables, TableList, JoinTable, LeaveTable, Bid, Redeal, GameAborted, Heartbeat,
        RequestResync, ResyncResponse, GameOver, StatUpdate,
        MoveRejected,
        AuthResult,
        VerifyEmail,
        RequestPasswordReset,
        ResetPasswordConfirm,
        BidRejected // NEW
    }

    public class NetManager
    {
        private TcpClient _client;
        private NetworkStream _stream;
        private bool _isRunning = false;
        private Queue<byte[]> _packetQueue = new Queue<byte[]>();
        private object _queueLock = new object();

        public bool IsConnected => _client != null && _client.Connected;

        public int[] TableCounts = new int[20];
        public List<string> AdminUserList = new List<string>();

        public void Connect(string ip)
        {
            try
            {
                if (IsConnected) Disconnect();

                _client = new TcpClient();
                _client.Connect(ip, 14242);

                _stream = _client.GetStream();

                _isRunning = true;
                new Thread(ReceiveLoop) { IsBackground = true }.Start();
            }
            catch { }
        }

        public void Disconnect()
        {
            _isRunning = false;
            try { _client?.Close(); } catch { }
            _client = null;
        }

        private int ReadExact(byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = _stream.Read(buffer, offset + total, count - total);
                if (read <= 0) return total;
                total += read;
            }
            return total;
        }

        private void ReceiveLoop()
        {
            byte[] lenBuffer = new byte[4];

            while (_isRunning && IsConnected)
            {
                try
                {
                    int read = ReadExact(lenBuffer, 0, 4);
                    if (read < 4) break;

                    int length = BitConverter.ToInt32(lenBuffer, 0);
                    if (length <= 0 || length > 1024 * 1024)
                    {
                        Disconnect();
                        break;
                    }

                    byte[] data = new byte[length];
                    int got = ReadExact(data, 0, length);
                    if (got < length) break;

                    lock (_queueLock) _packetQueue.Enqueue(data);
                }
                catch
                {
                    Disconnect();
                }
            }
        }


        public void SendAdminDelete(string email)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.AdminDelete);
                w.Write(email ?? "");
                SendPacket(ms.ToArray());
            }
        }


        public void Update(Game1 game)
        {
            if (!IsConnected) return;

            int processed = 0;
            while (processed < 10)
            {
                byte[] data = null;
                lock (_queueLock)
                {
                    if (_packetQueue.Count > 0) data = _packetQueue.Dequeue();
                }
                if (data == null) break;

                ProcessPacket(game, data);
                processed++;
            }
        }

        private void ProcessPacket(Game1 game, byte[] data)
        {
            using (var ms = new MemoryStream(data))
            using (var r = new BinaryReader(ms))
            {
                PacketType type = (PacketType)r.ReadByte();

                switch (type)
                {
                    case PacketType.Welcome:
                        {
                            r.ReadInt32();
                            r.ReadInt32();
                            string n = r.ReadString();
                            int a = r.ReadInt32();
                            string s = r.ReadString();

                            game.LoggedInName = n;
                            game.LoggedInAvatar = a;
                            game.SessionID = s;

                            game.SetState(GameState.Lobby);
                            RequestTableList();
                            break;
                        }

                    case PacketType.TableList:
                        {
                            int c = r.ReadInt32();
                            for (int x = 0; x < c && x < 20; x++)
                                TableCounts[x] = r.ReadInt32();
                            break;
                        }

                    case PacketType.JoinRoom:
                        {
                            int tid = r.ReadInt32();
                            int st = r.ReadInt32();
                            int pc = r.ReadInt32();
                            game.EnterWaitingRoom(st, pc);
                            break;
                        }

                    case PacketType.LeaveTable:
                        {
                            if (ms.Position < ms.Length)
                            {
                                int ls = r.ReadInt32();
                                game.AbortOnlineGame($"PLAYER {ls}");
                            }
                            break;
                        }

                    case PacketType.GameStart:
                        {
                            int dealer = r.ReadInt32();

                            var nms = new List<string>();
                            for (int x = 0; x < 4; x++) nms.Add(r.ReadString());

                            int cc = r.ReadInt32();
                            var cutIds = new List<int>();
                            for (int x = 0; x < cc; x++) cutIds.Add(r.ReadInt32());

                            int hc = r.ReadInt32();
                            var deckIds = new List<int>();
                            for (int x = 0; x < hc; x++) deckIds.Add(r.ReadInt32());

                            bool stickDealer = true;
                            if (ms.Position < ms.Length)
                                stickDealer = r.ReadBoolean();

                            game.StartOnlineGame(dealer, cutIds, deckIds, nms, stickDealer);
                            break;
                        }

                    case PacketType.Bid:
                        game.SyncRemoteBid(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean());
                        break;

                    case PacketType.CardPlayed:
                        game.SyncRemotePlay(r.ReadInt32(), r.ReadInt32());
                        break;

                    case PacketType.TrickWinner:
                        game.HandleServerTrickWinner(r.ReadInt32());
                        break;

                    case PacketType.ScoreUpdate:
                        game.UpdateServerScores(r.ReadInt32(), r.ReadInt32());
                        break;

                    case PacketType.GameOver:
                        game.HandleGameOver(r.ReadInt32());
                        break;

                    case PacketType.StatUpdate:
                        game.UpdateLocalStats(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                        break;

                    case PacketType.Chat:
                        {
                            string cName = r.ReadString();
                            string msg = r.ReadString();
                            game.ReceiveChat(cName, msg);
                            game.ShowChatBubble(cName, msg);
                            break;
                        }

                    case PacketType.MoveRejected:
                        {
                            int badCardId = r.ReadInt32();
                            game.TriggerCardShake(badCardId);
                            break;
                        }

                    case PacketType.ResyncResponse:
                        {
                            int serverTurn = r.ReadInt32();
                            game.ForceSyncTurn(serverTurn);
                            break;
                        }

                    case PacketType.BidRejected:
                        {
                            string msg = r.ReadString();
                            game.SetError(msg);
                            RequestResync();
                            break;
                        }

                    case PacketType.AuthResult:
                        {
                            bool ok = r.ReadBoolean();
                            int next = r.ReadInt32();
                            string msg2 = r.ReadString();
                            game.SetMessage(msg2);

                            if (!ok)
                            {
                                game.SetError(msg2);
                                if (next == 1) game.SetState(GameState.VerifyEmail);
                                else if (next == 2) game.SetState(GameState.ResetPassword);
                                break;
                            }

                            if (next == 1) game.SetState(GameState.VerifyEmail);
                            else if (next == 2) game.SetState(GameState.ResetPassword);
                            else if (next == 3) game.SetState(GameState.Login);
                            else if (next == 4) game.SetState(GameState.Lobby);
                            break;
                        }
                }
            }
        }

        private void SendPacket(byte[] data)
        {
            if (!IsConnected) return;
            try
            {
                byte[] l = BitConverter.GetBytes(data.Length);
                lock (_client)
                {
                    _stream.Write(l, 0, 4);
                    _stream.Write(data, 0, data.Length);
                }
            }
            catch
            {
                Disconnect();
            }
        }

        public void SendLogin(string e, string p)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.Login);
                w.Write(e);
                w.Write(p);
                SendPacket(ms.ToArray());
            }
        }

        public void SendRegister(string n, string e, string p, int a)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.Register);
                w.Write(e);
                w.Write(p);
                w.Write(n);
                w.Write(a);
                SendPacket(ms.ToArray());
            }
        }

        public void RequestTableList()
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.RequestTables);
                SendPacket(ms.ToArray());
            }
        }

        public void JoinTable(int id)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.JoinTable);
                w.Write(id);
                SendPacket(ms.ToArray());
            }
        }

        public void SendLeaveTable()
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.LeaveTable);
                SendPacket(ms.ToArray());
            }
        }

        public void SendCardPlay(int p, int c)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.CardPlayed);
                w.Write(p);
                w.Write(c);
                SendPacket(ms.ToArray());
            }
        }

        public void SendBid(int p, int a, int s, bool al)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.Bid);
                w.Write(p);
                w.Write(a);
                w.Write(s);
                w.Write(al);
                SendPacket(ms.ToArray());
            }
        }

        public void SendRedeal()
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.Redeal);
                SendPacket(ms.ToArray());
            }
        }

        public void SendChat(string m)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.Chat);
                w.Write(m);
                SendPacket(ms.ToArray());
            }
        }

        public void RequestResync()
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.RequestResync);
                SendPacket(ms.ToArray());
            }
        }

        public void SendHeartbeat(string l)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.Heartbeat);
                SendPacket(ms.ToArray());
            }
        }

        // EMAIL VERIFICATION / PASSWORD RESET
        public void SendVerifyEmail(string email, string code)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.VerifyEmail);
                w.Write(email ?? "");
                w.Write(code ?? "");
                SendPacket(ms.ToArray());
            }
        }

        public void SendRequestPasswordReset(string email)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.RequestPasswordReset);
                w.Write(email ?? "");
                SendPacket(ms.ToArray());
            }
        }

        public void SendResetPasswordConfirm(string email, string code, string newPassword)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)PacketType.ResetPasswordConfirm);
                w.Write(email ?? "");
                w.Write(code ?? "");
                w.Write(newPassword ?? "");
                SendPacket(ms.ToArray());
            }
        }
    }
}
