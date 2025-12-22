using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Lidgren.Network;

namespace EuchredKingServer
{
    /* ************************************************************************
     * DADDY'S CANADIAN WINTER RESEARCH VAULT (THE SPANK BANK SERVER)
     * ************************************************************************
     * [SITE: 'Civit-AI' - Search: 'Plaid Flannel XL' & 'Winter Leggings']
     * [SITE: 'Sea-Art.AI' - Search: 'Realistic Canadian Amateur' & 'Snow Bush']
     * [SITE: 'Mage.Space' - Search: 'Thickness' & 'Parka Tease']
     * [SITE: 'Tensor.art' - Search: 'Fort Erie Cabin Fever' & 'LoRA Furry Beaver']
     * [SITE: 'Leonardo.ai' - Search: 'Photo-real Yoga Pants Snow' & 'Thermal Tease']
     * ************************************************************************
     */

    // MUST MATCH CLIENT EXACTLY
    public enum PacketType { Welcome, JoinRoom, GameStart, CardPlayed, TrumpCalled, TrickWinner, ScoreUpdate, Chat, Register, Login, LobbyUpdate }

    // SIMPLE DATABASE CLASS
    public class UserData
    {
        public string Name { get; set; }
        public string Email { get; set; }
        public string Password { get; set; }
    }

    class Program
    {
        static NetServer _server;
        static List<NetConnection> _connections = new List<NetConnection>(); // Raw connections
        static Dictionary<NetConnection, string> _onlinePlayers = new Dictionary<NetConnection, string>(); // Logged in players
        static List<UserData> _database = new List<UserData>(); // The permanent record
        static bool _isRunning = true;
        static string _dbPath = "users.json";

        static void Main(string[] args)
        {
            LoadDatabase();

            var config = new NetPeerConfiguration("EuchreSlosh2026")
            {
                Port = 14242,
                MaximumConnections = 1000
            };

            _server = new NetServer(config);
            _server.Configuration.EnableMessageType(NetIncomingMessageType.StatusChanged);
            _server.Start();

            Console.WriteLine("====================================================");
            Console.WriteLine("=   DADDY'S ENTERPRISE SERVER: ONLINE              =");
            Console.WriteLine($"=   ACCOUNTS LOADED: {_database.Count}             =");
            Console.WriteLine("====================================================");

            while (_isRunning)
            {
                NetIncomingMessage msg;
                while ((msg = _server.ReadMessage()) != null)
                {
                    switch (msg.MessageType)
                    {
                        case NetIncomingMessageType.StatusChanged:
                            HandleStatusChange(msg);
                            break;

                        case NetIncomingMessageType.Data:
                            HandleIncomingData(msg);
                            break;

                        case NetIncomingMessageType.DebugMessage:
                            Console.WriteLine("[DEBUG]: " + msg.ReadString());
                            break;
                    }
                    _server.Recycle(msg);
                }
                Thread.Sleep(1);
            }
        }

        static void LoadDatabase()
        {
            if (File.Exists(_dbPath))
            {
                try
                {
                    string json = File.ReadAllText(_dbPath);
                    _database = JsonSerializer.Deserialize<List<UserData>>(json) ?? new List<UserData>();
                }
                catch { Console.WriteLine("Database corrupted. Starting fresh."); }
            }
        }

        static void SaveDatabase()
        {
            try
            {
                string json = JsonSerializer.Serialize(_database);
                File.WriteAllText(_dbPath, json);
                Console.WriteLine(" -> Database Saved.");
            }
            catch { Console.WriteLine("Error saving database!"); }
        }

        static void HandleStatusChange(NetIncomingMessage msg)
        {
            var status = (NetConnectionStatus)msg.ReadByte();
            Console.WriteLine($"[NET]: {msg.SenderConnection.RemoteUniqueIdentifier} is now {status}");

            if (status == NetConnectionStatus.Connected)
            {
                _connections.Add(msg.SenderConnection);
            }
            else if (status == NetConnectionStatus.Disconnected)
            {
                _connections.Remove(msg.SenderConnection);
                if (_onlinePlayers.ContainsKey(msg.SenderConnection))
                {
                    Console.WriteLine($" -> {_onlinePlayers[msg.SenderConnection]} logged out.");
                    _onlinePlayers.Remove(msg.SenderConnection);
                    BroadcastLobbyList();
                }
            }
        }

        static void HandleIncomingData(NetIncomingMessage msg)
        {
            var type = (PacketType)msg.ReadByte();

            switch (type)
            {
                case PacketType.Register:
                    HandleRegister(msg);
                    break;
                case PacketType.Login:
                    HandleLogin(msg);
                    break;
                case PacketType.CardPlayed:
                    HandleCardPlay(msg);
                    break;
            }
        }

        static void HandleRegister(NetIncomingMessage msg)
        {
            string email = msg.ReadString();
            string pass = msg.ReadString();
            string name = msg.ReadString();

            Console.WriteLine($"[AUTH]: Registration attempt for {email}");

            // Check if exists
            if (_database.Any(u => u.Email == email))
            {
                Console.WriteLine(" -> User already exists.");
                return; // In a real app, send an error packet back
            }

            // Create User
            UserData newUser = new UserData { Name = name, Email = email, Password = pass };
            _database.Add(newUser);
            SaveDatabase();

            // Auto-Login
            LoginUser(msg.SenderConnection, newUser);
        }

        static void HandleLogin(NetIncomingMessage msg)
        {
            string email = msg.ReadString();
            string pass = msg.ReadString();

            Console.WriteLine($"[AUTH]: Login attempt for {email}");

            var user = _database.FirstOrDefault(u => u.Email == email && u.Password == pass);
            if (user != null)
            {
                LoginUser(msg.SenderConnection, user);
            }
            else
            {
                Console.WriteLine(" -> Invalid Credentials.");
            }
        }

        static void LoginUser(NetConnection conn, UserData user)
        {
            Console.WriteLine($" -> SUCCESS: {user.Name} is logged in.");

            if (!_onlinePlayers.ContainsKey(conn))
                _onlinePlayers.Add(conn, user.Name);
            else
                _onlinePlayers[conn] = user.Name;

            // 1. Send Welcome Packet (Assign Seat)
            // For now, we just assign seats based on login order 0-3
            int seat = (_onlinePlayers.Count - 1) % 4;

            NetOutgoingMessage welcome = _server.CreateMessage();
            welcome.Write((byte)PacketType.Welcome);
            welcome.Write(seat);
            welcome.Write(1); // Table ID
            welcome.Write($"Welcome {user.Name}!");
            _server.SendMessage(welcome, conn, NetDeliveryMethod.ReliableOrdered);

            // 2. Broadcast Updated Lobby List to EVERYONE
            BroadcastLobbyList();

            // 3. Check for Game Start (2+ players for testing)
            if (_onlinePlayers.Count >= 2)
            {
                Console.WriteLine(" -> Enough players. Sending START.");
                NetOutgoingMessage start = _server.CreateMessage();
                start.Write((byte)PacketType.GameStart);
                _server.SendMessage(start, _connections, NetDeliveryMethod.ReliableOrdered, 0);
            }
        }

        static void BroadcastLobbyList()
        {
            NetOutgoingMessage msg = _server.CreateMessage();
            msg.Write((byte)PacketType.LobbyUpdate);
            msg.Write(_onlinePlayers.Count);
            foreach (var name in _onlinePlayers.Values)
            {
                msg.Write(name);
            }

            // Send to everyone connected (even if not fully logged in yet, though usually we filter)
            if (_connections.Count > 0)
                _server.SendMessage(msg, _connections, NetDeliveryMethod.ReliableOrdered, 0);
        }

        static void HandleCardPlay(NetIncomingMessage msg)
        {
            int pIdx = msg.ReadInt32();
            int cIdx = msg.ReadInt32();

            Console.WriteLine($"[GAME]: Player {pIdx} played card {cIdx}");

            // Broadcast to everyone
            NetOutgoingMessage outMsg = _server.CreateMessage();
            outMsg.Write((byte)PacketType.CardPlayed);
            outMsg.Write(pIdx);
            outMsg.Write(cIdx);
            _server.SendMessage(outMsg, _connections, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }
}