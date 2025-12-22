using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Audio;
using Lidgren.Network;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace EuchreSloshfest26
{
    // --- NETWORKING ---
    public enum PacketType { Welcome, JoinRoom, GameStart, CardPlayed, TrumpCalled, TrickWinner, ScoreUpdate, Chat, Register, Login, LobbyUpdate }

    public class NetManager
    {
        private NetClient _client;
        public string StatusMsg = "DISCONNECTED";
        public List<string> LobbyPlayers = new List<string>();
        public bool IsConnected => _client != null && _client.ConnectionStatus == NetConnectionStatus.Connected;

        public void Connect(string ip)
        {
            var config = new NetPeerConfiguration("EuchreSlosh2026");
            _client = new NetClient(config);
            _client.Start();
            _client.Connect(ip, 14242);
            StatusMsg = "PINGING SERVER...";
        }

        public void SendLogin(string email, string pass) { SendAuth(PacketType.Login, email, pass, ""); }
        public void SendRegister(string name, string email, string pass) { SendAuth(PacketType.Register, email, pass, name); }

        private void SendAuth(PacketType type, string email, string pass, string name)
        {
            if (!IsConnected) Connect("127.0.0.1");
            NetOutgoingMessage msg = _client.CreateMessage();
            msg.Write((byte)type);
            msg.Write(email);
            msg.Write(pass);
            if (!string.IsNullOrEmpty(name)) msg.Write(name);
            _client.SendMessage(msg, NetDeliveryMethod.ReliableOrdered);
        }

        public void SendCardPlay(int pIdx, int cIdx)
        {
            if (!IsConnected) return;
            NetOutgoingMessage outMsg = _client.CreateMessage();
            outMsg.Write((byte)PacketType.CardPlayed);
            outMsg.Write(pIdx);
            outMsg.Write(cIdx);
            _client.SendMessage(outMsg, NetDeliveryMethod.ReliableOrdered);
        }

        public void Update(Game1 game)
        {
            if (_client == null) return;
            NetIncomingMessage msg;
            while ((msg = _client.ReadMessage()) != null)
            {
                switch (msg.MessageType)
                {
                    case NetIncomingMessageType.StatusChanged:
                        var status = (NetConnectionStatus)msg.ReadByte();
                        StatusMsg = status.ToString().ToUpper();
                        break;
                    case NetIncomingMessageType.Data:
                        var type = (PacketType)msg.ReadByte();
                        if (type == PacketType.Welcome)
                        {
                            game.LocalPlayerIndex = msg.ReadInt32();
                            int t = msg.ReadInt32();
                            game.SetMessage($"SEAT {game.LocalPlayerIndex} ASSIGNED.");
                        }
                        else if (type == PacketType.GameStart) game.StartOnlineGame();
                        else if (type == PacketType.CardPlayed) game.SyncRemotePlay(msg.ReadInt32(), msg.ReadInt32());
                        else if (type == PacketType.LobbyUpdate)
                        {
                            int count = msg.ReadInt32();
                            LobbyPlayers.Clear();
                            for (int i = 0; i < count; i++) LobbyPlayers.Add(msg.ReadString());
                        }
                        break;
                }
                _client.Recycle(msg);
            }
        }
    }

    // --- FULL STATS ENGINE ---
    public class GameStats
    {
        public int Wins { get; set; } = 0;
        public int Losses { get; set; } = 0;
        public int CurrentWinStreak { get; set; } = 0;
        public int LongestStreak { get; set; } = 0;
        public int HandsGoneAlone { get; set; } = 0;
        public int EuchresInflicted { get; set; } = 0;
        public int MarchesWon { get; set; } = 0;
        public int SkunksDelivered { get; set; } = 0;

        public bool StickTheDealer { get; set; } = true;
        public bool FastPlay { get; set; } = false;
        public bool DebugMode { get; set; } = false;
        public bool SoundEnabled { get; set; } = true;
    }

    public enum GameState { Welcome, Settings, Achievements, Login, Lobby, Dealing, Bidding1, Bidding2, Discarding, Playing, RoundOver, GameOver }
    public enum Suit { Hearts = 0, Diamonds = 1, Clubs = 2, Spades = 3 }
    public enum Rank { Nine = 9, Ten = 10, Jack = 11, Queen = 12, King = 13, Ace = 14 }

    public class Card
    {
        public Suit Suit; public Rank Rank;
        public Rectangle SourceRect; public Rectangle Hitbox;
        public Vector2 CurrentPos; public Vector2 TargetPos;
        public static Rectangle CardBack = new Rectangle(857, 67, 40, 59);

        public Card(Suit s, Rank r, Vector2 startPos)
        {
            Suit = s; Rank = r; CurrentPos = startPos; TargetPos = startPos;
            int col = (Rank == Rank.Ace) ? 0 : (int)Rank - 1;
            SourceRect = new Rectangle(11 + (col * 65), 2 + ((int)Suit * 65), 41, 59);
            Hitbox = new Rectangle((int)CurrentPos.X, (int)CurrentPos.Y, 82, 118);
        }
        public void Update() { CurrentPos = Vector2.Lerp(CurrentPos, TargetPos, 0.12f); Hitbox = new Rectangle((int)CurrentPos.X, (int)CurrentPos.Y, 82, 118); }
    }

    public class UIButton { public string Text; public Rectangle Bounds; public Action OnClick; public UIButton(string t, Rectangle b, Action a) { Text = t; Bounds = b; OnClick = a; } }

    public class Game1 : Game
    {
        private GraphicsDeviceManager _graphics;
        private SpriteBatch _spriteBatch;
        private SpriteFont _font;
        private Texture2D _pixel, _cardSheet;
        private SoundEffect _sfxSnap, _sfxShuffle, _sfxPester;

        private GameState _state = GameState.Welcome;
        private GameStats _stats = new GameStats();
        private NetManager _network = new NetManager();
        public int LocalPlayerIndex = 0;

        private List<Card> _deck, _table = new List<Card>();
        private List<Card>[] _hands = new List<Card>[4];
        private List<UIButton> _uiButtons = new List<UIButton>();
        private Card _upCard;
        private Suit _trump, _ledSuit = (Suit)(-1);

        private int[] _teamScore = new int[2], _tricksWon = new int[2];
        private int _dealer = 0, _turn = 0, _makerIdx = -1;
        private bool _isAlone = false, _showQuitConfirm = false;
        private double _timer = 0;
        private string _msg = "", _errorMsg = "";
        private MouseState _lastMS;

        // Login Variables
        private string _regName = "", _regEmail = "", _regPass = "";
        private int _activeInput = 0;

        private Vector2[] _playerPos = { new Vector2(560, 520), new Vector2(40, 240), new Vector2(560, 20), new Vector2(1050, 240) };
        private Vector2 _centerPos = new Vector2(500, 230);
        private Rectangle _tableBox = new Rectangle(400, 180, 480, 200);

        public Game1()
        {
            _graphics = new GraphicsDeviceManager(this); Content.RootDirectory = "Content"; IsMouseVisible = true;
            _graphics.PreferredBackBufferWidth = 1280; _graphics.PreferredBackBufferHeight = 720;
            Window.TextInput += OnTextInput;
        }

        protected override void Initialize() { for (int i = 0; i < 4; i++) _hands[i] = new List<Card>(); LoadStats(); base.Initialize(); }
        protected override void LoadContent() { _spriteBatch = new SpriteBatch(GraphicsDevice); _font = Content.Load<SpriteFont>("ScoreFont"); _pixel = new Texture2D(GraphicsDevice, 1, 1); _pixel.SetData(new[] { Color.White }); _cardSheet = Content.Load<Texture2D>("cardsLarge_tilemap"); try { _sfxSnap = Content.Load<SoundEffect>("card_snap"); _sfxShuffle = Content.Load<SoundEffect>("shuffle"); } catch { } }

        private void OnTextInput(object sender, TextInputEventArgs e)
        {
            if (_state != GameState.Login) return;
            if (e.Key == Keys.Enter)
            {
                if (_regName.Length > 0) _network.SendRegister(_regName, _regEmail, _regPass);
                else _network.SendLogin(_regEmail, _regPass);
                return;
            }
            if (e.Key == Keys.Back)
            {
                if (_activeInput == 0 && _regName.Length > 0) _regName = _regName[..^1];
                if (_activeInput == 1 && _regEmail.Length > 0) _regEmail = _regEmail[..^1];
                if (_activeInput == 2 && _regPass.Length > 0) _regPass = _regPass[..^1];
            }
            else if (e.Key == Keys.Tab)
            {
                _activeInput = (_activeInput + 1) % 3;
            }
            else if (_font.Characters.Contains(e.Character))
            {
                if (_activeInput == 0) _regName += e.Character;
                if (_activeInput == 1) _regEmail += e.Character;
                if (_activeInput == 2) _regPass += e.Character;
            }
        }

        private void LoadStats() { if (File.Exists("stats.json")) _stats = JsonSerializer.Deserialize<GameStats>(File.ReadAllText("stats.json")); }
        private void SaveStats() { File.WriteAllText("stats.json", JsonSerializer.Serialize(_stats)); }
        public void SetMessage(string s) => _msg = s;
        public void StartOnlineGame() { _state = GameState.Dealing; ResetGame(); StartNewRound(); _showQuitConfirm = false; }
        private void ResetGame() { _teamScore[0] = 0; _teamScore[1] = 0; _dealer = 0; _tricksWon[0] = 0; _tricksWon[1] = 0; }
        private void StartNewRound()
        {
            _deck = new List<Card>(); foreach (Suit s in Enum.GetValues(typeof(Suit))) foreach (Rank r in Enum.GetValues(typeof(Rank))) _deck.Add(new Card(s, r, _playerPos[0]));
            _deck = _deck.OrderBy(x => Guid.NewGuid()).ToList(); foreach (var h in _hands) h.Clear(); _table.Clear(); _upCard = null; _tricksWon[0] = 0; _tricksWon[1] = 0; _msg = "DEALING..."; _state = GameState.Dealing; _makerIdx = -1; _ledSuit = (Suit)(-1);
        }

        protected override void Update(GameTime gameTime)
        {
            MouseState ms = Mouse.GetState(); _network.Update(this);
            foreach (var hand in _hands) foreach (var c in hand) c.Update();
            foreach (var c in _table) c.Update();
            if (_upCard != null) _upCard.Update();

            if (_showQuitConfirm)
            {
                _uiButtons.Clear();
                _uiButtons.Add(new UIButton("YES (QUIT)", new Rectangle(500, 350, 100, 50), () => { _state = GameState.Welcome; _showQuitConfirm = false; }));
                _uiButtons.Add(new UIButton("NO", new Rectangle(620, 350, 100, 50), () => _showQuitConfirm = false));
                if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
                _lastMS = ms; return;
            }

            switch (_state)
            {
                case GameState.Welcome: UpdateWelcomeUI(ms); break;
                case GameState.Settings: UpdateSettingsUI(ms); break;
                case GameState.Achievements: UpdateAchievementsUI(ms); break;
                case GameState.Login: UpdateLoginUI(ms); break;
                case GameState.Lobby: UpdateLobbyUI(ms); break;
                case GameState.Dealing: UpdateDealing(gameTime); break;
                case GameState.Bidding1: UpdateBidding(ms, gameTime); break;
                case GameState.Bidding2: UpdateBidding(ms, gameTime); break;
                case GameState.Discarding: HandleMouseInput(ms); break;
                case GameState.Playing:
                    // DADDY: Logic to determine when trick ends (3 cards for Alone, 4 otherwise)
                    int cardsNeeded = _isAlone ? 3 : 4;

                    if (_turn == LocalPlayerIndex) HandleMouseInput(ms);

                    // Wait for the correct number of cards before resolving
                    if (_table.Count == cardsNeeded && (_timer += gameTime.ElapsedGameTime.TotalMilliseconds) > 1500) ResolveTrick();
                    else if (_turn != LocalPlayerIndex && _table.Count < cardsNeeded && (_timer += gameTime.ElapsedGameTime.TotalMilliseconds) > 1000) CPUPlay();
                    break;
            }
            if (IsGameActive() && ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released)
            {
                if (new Rectangle(1150, 10, 100, 40).Contains(ms.Position)) _showQuitConfirm = true;
            }
            _lastMS = ms; base.Update(gameTime);
        }

        private bool IsGameActive() => _state == GameState.Dealing || _state == GameState.Bidding1 || _state == GameState.Bidding2 || _state == GameState.Playing || _state == GameState.Discarding;

        // --- GAME MECHANICS ---
        private void UpdateDealing(GameTime gt)
        {
            if ((_timer += gt.ElapsedGameTime.TotalMilliseconds) > (_stats.FastPlay ? 20 : 100))
            {
                _timer = 0;
                if (_hands.Sum(h => h.Count) < 20)
                {
                    int t = _hands.Sum(h => h.Count) % 4; _hands[t].Add(_deck[_hands.Sum(h => h.Count)]); UpdateHandTargets(t);
                    if (_stats.SoundEnabled && _sfxShuffle != null) _sfxShuffle.Play();
                }
                else
                {
                    _upCard = _deck[20]; _upCard.TargetPos = new Vector2(600, 240); _state = GameState.Bidding1; _turn = (_dealer + 1) % 4;
                    for (int i = 0; i < 4; i++) SortHand(i);
                }
            }
        }

        private void UpdateBidding(MouseState ms, GameTime gt)
        {
            _uiButtons.Clear();
            if (_turn == LocalPlayerIndex)
            {
                if (_state == GameState.Bidding1)
                {
                    _uiButtons.Add(new UIButton("ORDER UP", new Rectangle(300, 440, 150, 40), () => { OrderUp(_upCard.Suit, false); }));
                    _uiButtons.Add(new UIButton("ALONE", new Rectangle(460, 440, 150, 40), () => { OrderUp(_upCard.Suit, true); }));
                    _uiButtons.Add(new UIButton("PASS", new Rectangle(620, 440, 150, 40), Pass));
                }
                else
                {
                    _uiButtons.Add(new UIButton("S", new Rectangle(350, 440, 50, 40), () => CallTrump(Suit.Spades)));
                    _uiButtons.Add(new UIButton("H", new Rectangle(410, 440, 50, 40), () => CallTrump(Suit.Hearts)));
                    _uiButtons.Add(new UIButton("C", new Rectangle(470, 440, 50, 40), () => CallTrump(Suit.Clubs)));
                    _uiButtons.Add(new UIButton("D", new Rectangle(530, 440, 50, 40), () => CallTrump(Suit.Diamonds)));
                    _uiButtons.Add(new UIButton("PASS", new Rectangle(600, 440, 150, 40), Pass));
                }
                if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
            }
            else if ((_timer += 16) > 1500) Pass();
        }

        private void OrderUp(Suit s, bool alone) { _trump = s; _makerIdx = _turn; _isAlone = alone; StartPlaying(); }
        private void CallTrump(Suit s) { _trump = s; _makerIdx = _turn; _isAlone = false; StartPlaying(); }
        private void Pass() { _turn = (_turn + 1) % 4; if (_turn == (_dealer + 1) % 4) { if (_state == GameState.Bidding1) _state = GameState.Bidding2; else StartNewRound(); } _timer = 0; }

        private void StartPlaying()
        {
            _state = GameState.Playing; _upCard = null; _turn = (_dealer + 1) % 4;
            if (_isAlone)
            {
                int partnerIdx = (_makerIdx + 2) % 4; _hands[partnerIdx].Clear();
                if (_turn == partnerIdx) _turn = (_turn + 1) % 4; // Skip partner immediately
            }
            for (int i = 0; i < 4; i++) SortHand(i);
        }

        private void SortHand(int pIdx)
        {
            if (_hands[pIdx].Count == 0) return;
            bool trumpActive = (_state == GameState.Playing || _state == GameState.Discarding);
            _hands[pIdx] = _hands[pIdx].OrderByDescending(c => {
                if (trumpActive && GetActualSuit(c, _trump) == _trump) return 100;
                return (int)GetActualSuit(c, trumpActive ? _trump : Suit.Spades);
            }).ThenByDescending(c => {
                if (trumpActive && IsLeftBower(c, _trump)) return 100;
                return (int)c.Rank;
            }).ToList();
            UpdateHandTargets(pIdx);
        }

        private void ResolveTrick()
        {
            int win = -1, best = -1, lead = (_turn - _table.Count + 4) % 4;
            for (int i = 0; i < _table.Count; i++) { int p = GetPower(_table[i], _trump, _ledSuit); if (p > best) { best = p; win = (lead + i) % 4; } }
            _tricksWon[win % 2]++; _turn = win; _table.Clear(); _ledSuit = (Suit)(-1);
            if (_hands.All(h => h.Count == 0))
            {
                int w = (_tricksWon[0] > _tricksWon[1]) ? 0 : 1;
                bool march = _tricksWon[w] == 5; int pts = march ? 2 : 1;
                if (w != _makerIdx % 2) { pts = 2; _stats.EuchresInflicted++; } else if (march) { _stats.MarchesWon++; if (_isAlone) { pts = 4; _stats.HandsGoneAlone++; } }
                _teamScore[w] += pts; _dealer = (_dealer + 1) % 4;
                if (w == 0) { _stats.Wins++; _stats.CurrentWinStreak++; if (_stats.CurrentWinStreak > _stats.LongestStreak) _stats.LongestStreak = _stats.CurrentWinStreak; } else { _stats.Losses++; _stats.CurrentWinStreak = 0; }
                if (_teamScore[w] >= 10 && _teamScore[1 - w] == 0) _stats.SkunksDelivered++;
                SaveStats();
                if (_teamScore[w] >= 10) _state = GameState.GameOver; else StartNewRound();
            }
            _timer = 0;
        }

        private void CPUPlay()
        {
            // DADDY: SAFETY CHECK - CPU SHOULD NEVER PLAY FOR THE SITTING PARTNER
            if (_isAlone && _turn == (_makerIdx + 2) % 4)
            {
                _turn = (_turn + 1) % 4; // Skip them
                return;
            }

            var valid = _hands[_turn].Where(c => IsValidMove(_turn, c)).ToList();
            if (valid.Any()) PlayCard(_turn, _hands[_turn].IndexOf(valid[0]));
        }

        private bool IsValidMove(int pIdx, Card c) { if (_table.Count == 0) return true; bool hasS = _hands[pIdx].Any(x => GetActualSuit(x, _trump) == _ledSuit); return !hasS || GetActualSuit(c, _trump) == _ledSuit; }
        public static Suit GetActualSuit(Card c, Suit t) => (c.Rank == Rank.Jack && IsLeftBower(c, t)) ? t : c.Suit;
        public static bool IsLeftBower(Card c, Suit t) { if (c.Rank != Rank.Jack) return false; if (t == Suit.Spades) return c.Suit == Suit.Clubs; if (t == Suit.Clubs) return c.Suit == Suit.Spades; if (t == Suit.Hearts) return c.Suit == Suit.Diamonds; if (t == Suit.Diamonds) return c.Suit == Suit.Hearts; return false; }
        public int GetPower(Card c, Suit t, Suit l) { if (c.Rank == Rank.Jack && c.Suit == t) return 1000; if (IsLeftBower(c, t)) return 999; if (GetActualSuit(c, t) == t) return 500 + (int)c.Rank; if (l != (Suit)(-1) && GetActualSuit(c, t) == l) return 100 + (int)c.Rank; return (int)c.Rank; }
        public void SyncRemotePlay(int pIdx, int cIdx) { if (pIdx >= 0 && pIdx < 4 && _hands[pIdx].Count > cIdx) PlayCard(pIdx, cIdx); }

        private void PlayCard(int pIdx, int cIdx)
        {
            // DADDY: FIX - Do not allow plays if table is "full" (3 cards for alone, 4 otherwise)
            int limit = _isAlone ? 3 : 4;
            if (_table.Count >= limit) return;

            if (_isAlone && pIdx == (_makerIdx + 2) % 4) return;
            if (pIdx == LocalPlayerIndex && _network.IsConnected) _network.SendCardPlay(pIdx, cIdx);

            Card c = _hands[pIdx][cIdx];
            if (_table.Count == 0) _ledSuit = GetActualSuit(c, _trump);

            c.TargetPos = _centerPos + new Vector2(_table.Count * 45, 0);
            _table.Add(c); _hands[pIdx].RemoveAt(cIdx); UpdateHandTargets(pIdx);

            _turn = (_turn + 1) % 4;
            if (_isAlone && _turn == (_makerIdx + 2) % 4) _turn = (_turn + 1) % 4; // SKIP PARTNER

            if (_stats.SoundEnabled && _sfxSnap != null) _sfxSnap.Play();
            _timer = 0; _errorMsg = "";
        }

        private void UpdateHandTargets(int pIdx)
        {
            int vPos = (pIdx - LocalPlayerIndex + 4) % 4;
            int spacing = (vPos == 0) ? 90 : 20;
            Vector2 offset = (vPos == 1 || vPos == 3) ? new Vector2(0, 40) : (vPos == 0 ? new Vector2(-220, 40) : new Vector2(-60, 40));
            for (int i = 0; i < _hands[pIdx].Count; i++) _hands[pIdx][i].TargetPos = _playerPos[vPos] + offset + new Vector2(i * spacing, 40);
        }

        // --- DRAW & MENUS ---
        private void UpdateWelcomeUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton("OFFLINE GAME", new Rectangle(440, 300, 400, 50), () => { LocalPlayerIndex = 0; ResetGame(); StartNewRound(); }));
            _uiButtons.Add(new UIButton("MULTIPLAYER", new Rectangle(440, 370, 400, 50), () => _state = GameState.Lobby));
            _uiButtons.Add(new UIButton("ACCOUNT / LOGIN", new Rectangle(440, 440, 400, 50), () => _state = GameState.Login));
            _uiButtons.Add(new UIButton("SETTINGS", new Rectangle(440, 510, 400, 50), () => _state = GameState.Settings));
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
        }
        private void UpdateSettingsUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton($"FAST PLAY: {_stats.FastPlay}", new Rectangle(440, 300, 400, 50), () => { _stats.FastPlay = !_stats.FastPlay; SaveStats(); }));
            _uiButtons.Add(new UIButton($"STICK DEALER: {_stats.StickTheDealer}", new Rectangle(440, 370, 400, 50), () => { _stats.StickTheDealer = !_stats.StickTheDealer; SaveStats(); }));
            _uiButtons.Add(new UIButton($"SOUND: {_stats.SoundEnabled}", new Rectangle(440, 440, 400, 50), () => { _stats.SoundEnabled = !_stats.SoundEnabled; SaveStats(); }));
            _uiButtons.Add(new UIButton($"DEBUG: {_stats.DebugMode}", new Rectangle(440, 510, 400, 50), () => { _stats.DebugMode = !_stats.DebugMode; SaveStats(); }));
            _uiButtons.Add(new UIButton("BACK", new Rectangle(540, 600, 200, 50), () => _state = GameState.Welcome));
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
        }
        private void UpdateAchievementsUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton("BACK", new Rectangle(540, 600, 200, 50), () => _state = GameState.Welcome));
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
        }
        private void UpdateLoginUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton("LOGIN", new Rectangle(440, 450, 150, 50), () => _network.SendLogin(_regEmail, _regPass)));
            _uiButtons.Add(new UIButton("REGISTER", new Rectangle(600, 450, 150, 50), () => _network.SendRegister(_regName, _regEmail, _regPass)));
            _uiButtons.Add(new UIButton("BACK", new Rectangle(520, 550, 150, 50), () => _state = GameState.Welcome)); // DADDY: FIXED BACK BUTTON
            if (ms.LeftButton == ButtonState.Pressed)
            {
                if (new Rectangle(500, 200, 300, 40).Contains(ms.Position)) _activeInput = 0;
                if (new Rectangle(500, 260, 300, 40).Contains(ms.Position)) _activeInput = 1;
                if (new Rectangle(500, 320, 300, 40).Contains(ms.Position)) _activeInput = 2;
                foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
            }
        }
        private void UpdateLobbyUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton("JOIN SERVER", new Rectangle(440, 600, 400, 50), () => _network.Connect("127.0.0.1")));
            _uiButtons.Add(new UIButton("BACK", new Rectangle(40, 650, 100, 40), () => _state = GameState.Welcome)); // DADDY: FIXED BACK BUTTON
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
        }
        private void HandleMouseInput(MouseState ms)
        {
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released)
                for (int i = 0; i < _hands[LocalPlayerIndex].Count; i++)
                    if (_hands[LocalPlayerIndex][i].Hitbox.Contains(ms.Position))
                    {
                        if (IsValidMove(LocalPlayerIndex, _hands[LocalPlayerIndex][i])) PlayCard(LocalPlayerIndex, i);
                        else { _errorMsg = "HEY! FOLLOW SUIT, YOU HOSER!"; if (_stats.SoundEnabled && _sfxPester != null) _sfxPester.Play(); }
                        break;
                    }
        }

        protected override void Draw(GameTime gameTime)
        {
            GraphicsDevice.Clear(Color.Black); _spriteBatch.Begin();
            _spriteBatch.Draw(_pixel, new Rectangle(0, 0, 1280, 720), new Color(20, 80, 40));
            if (IsGameActive()) _spriteBatch.Draw(_pixel, _tableBox, new Color(10, 50, 20));

            // QUIT BUTTON (Only in Game)
            if (IsGameActive())
            {
                Rectangle qBtn = new Rectangle(1150, 10, 100, 40);
                _spriteBatch.Draw(_pixel, qBtn, Color.Red); _spriteBatch.DrawString(_font, "QUIT", new Vector2(1165, 20), Color.White);
            }

            if (_state == GameState.Login)
            {
                _spriteBatch.DrawString(_font, "DADDY'S REGISTRATION OFFICE", new Vector2(400, 50), Color.Cyan);
                _spriteBatch.DrawString(_font, "NAME:", new Vector2(350, 210), Color.White); _spriteBatch.Draw(_pixel, new Rectangle(500, 200, 300, 40), _activeInput == 0 ? Color.Gold : Color.Gray); _spriteBatch.DrawString(_font, _regName, new Vector2(510, 210), Color.Black);
                _spriteBatch.DrawString(_font, "EMAIL:", new Vector2(350, 270), Color.White); _spriteBatch.Draw(_pixel, new Rectangle(500, 260, 300, 40), _activeInput == 1 ? Color.Gold : Color.Gray); _spriteBatch.DrawString(_font, _regEmail, new Vector2(510, 270), Color.Black);
                _spriteBatch.DrawString(_font, "PASS:", new Vector2(350, 330), Color.White); _spriteBatch.Draw(_pixel, new Rectangle(500, 320, 300, 40), _activeInput == 2 ? Color.Gold : Color.Gray); _spriteBatch.DrawString(_font, new string('*', _regPass.Length), new Vector2(510, 330), Color.Black);
                foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkGreen); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
            }
            else if (_state == GameState.Lobby)
            {
                _spriteBatch.DrawString(_font, "MULTIPLAYER LOBBY", new Vector2(450, 50), Color.Cyan);
                _spriteBatch.DrawString(_font, "PLAYERS ONLINE:", new Vector2(100, 150), Color.Gold);
                for (int i = 0; i < _network.LobbyPlayers.Count; i++) _spriteBatch.DrawString(_font, _network.LobbyPlayers[i], new Vector2(100, 200 + (i * 30)), Color.White);
                foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkGreen); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
            }
            else if (_state == GameState.Achievements)
            {
                _spriteBatch.DrawString(_font, "EUCHRE SLOSHFEST 2026", new Vector2(400, 50), Color.Cyan);
                string s = $"LONE WOLVES: {_stats.HandsGoneAlone}\nBOUNCES: {_stats.EuchresInflicted}\nBARN BURNERS: {_stats.MarchesWon}\nSKUNKS DELIVERED: {_stats.SkunksDelivered}\nLONGEST STREAK: {_stats.LongestStreak}";
                _spriteBatch.DrawString(_font, s, new Vector2(400, 200), Color.Gold);
                foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkGreen); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
            }
            else if (_state == GameState.Welcome || _state == GameState.Settings)
            {
                _spriteBatch.DrawString(_font, "EUCHRE SLOSHFEST 2026", new Vector2(400, 50), Color.Cyan);
                foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkGreen); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
                _spriteBatch.DrawString(_font, "NET: " + _network.StatusMsg, new Vector2(500, 650), Color.Lime);
            }
            else
            {
                _spriteBatch.DrawString(_font, $"US: {_teamScore[0]} | THEM: {_teamScore[1]}", new Vector2(50, 20), Color.White);
                _spriteBatch.DrawString(_font, $"TRICKS: US {_tricksWon[0]} | THEM {_tricksWon[1]}", new Vector2(850, 20), Color.Lime);
                _spriteBatch.DrawString(_font, _msg, new Vector2(450, 240), Color.Yellow);
                if (!string.IsNullOrEmpty(_errorMsg)) _spriteBatch.DrawString(_font, _errorMsg, new Vector2(450, 400), Color.Red);
                if (_state == GameState.Playing) _spriteBatch.DrawString(_font, $"TRUMP: {_trump}", new Vector2(50, 60), Color.Gold);
                for (int i = 0; i < 4; i++)
                {
                    int vPos = (i - LocalPlayerIndex + 4) % 4;
                    _spriteBatch.DrawString(_font, (i == LocalPlayerIndex ? "DADDY" : $"P{i}"), _playerPos[vPos], (_turn == i ? Color.Gold : Color.White));
                    if (i == _dealer) _spriteBatch.DrawString(_font, "(D)", _playerPos[vPos] + new Vector2(80, 0), Color.Cyan);
                    if (i == _makerIdx) _spriteBatch.DrawString(_font, "(M)", _playerPos[vPos] + new Vector2(110, 0), Color.Orange);
                    foreach (var c in _hands[i]) { Rectangle src = (i == LocalPlayerIndex || _stats.DebugMode) ? c.SourceRect : Card.CardBack; _spriteBatch.Draw(_cardSheet, c.Hitbox, src, Color.White); }
                }
                foreach (var c in _table) _spriteBatch.Draw(_cardSheet, c.Hitbox, c.SourceRect, Color.White);
                if (_upCard != null) _spriteBatch.Draw(_cardSheet, _upCard.Hitbox, _upCard.SourceRect, Color.White);
                if (_state == GameState.Bidding1 || _state == GameState.Bidding2) foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkBlue); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
            }

            if (_showQuitConfirm)
            {
                _spriteBatch.Draw(_pixel, new Rectangle(0, 0, 1280, 720), new Color(0, 0, 0, 150));
                _spriteBatch.Draw(_pixel, new Rectangle(400, 250, 480, 200), Color.DarkRed);
                _spriteBatch.DrawString(_font, "ARE YOU SURE YOU WANT TO QUIT?", new Vector2(420, 280), Color.White);
                foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.Gray); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
            }
            _spriteBatch.End(); base.Draw(gameTime);
        }
    }
}
