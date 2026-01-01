using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Audio;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace EuchreSloshfest26
{
    // --- ENUMS & DATA ---
    public enum GameState { Welcome, Settings, Achievements, Statistics, Help, Login, VerifyEmail, ForgotPassword, ResetPassword, Admin, Lobby, Waiting, SelectingDealer, DealerCutConfirmed, Dealing, Bidding1, Bidding2, Discarding, Playing, RoundOver, GameOver, GameAborted }
    public enum Suit { Hearts = 0, Diamonds = 1, Clubs = 2, Spades = 3 }
    public enum Rank { Nine = 9, Ten = 10, Jack = 11, Queen = 12, King = 13, Ace = 14 }
    public enum AiSkill { Easy, Medium, Hard }
    public enum TapMethod { Single, Double }
    public enum GameSpeed { Slow, Normal, Fast }

    public class StatBlock { public int GamesWon; public int GamesLost; public int GamesTotal => GamesWon + GamesLost; public int CurrentStreak; public int LongestWinStreak; public int LongestLoseStreak; public int HandsWon; public int HandsLost; public int TricksWon; public int TricksLost; public int LonersMade; public int TrumpCalls; public int Marches; public int EuchredCount; public int WasEuchred; }
    public class GameStats { public StatBlock SinglePlayer = new StatBlock(); public StatBlock MultiPlayer = new StatBlock(); public int CareerTricks => SinglePlayer.TricksWon + MultiPlayer.TricksWon; public int CareerWins => SinglePlayer.GamesWon + MultiPlayer.GamesWon; public int CareerLoners => SinglePlayer.LonersMade + MultiPlayer.LonersMade; }
    public class GameSettings { public AiSkill OpponentSkill = AiSkill.Medium; public bool StickTheDealer = true; public bool CanadianLoner = false; public bool AutoPlayDecisive = true; public TapMethod TapStyle = TapMethod.Single; public bool SoundEnabled = true; public GameSpeed Speed = GameSpeed.Normal; public bool FastPlay => Speed == GameSpeed.Fast; public int CardStyle = 0; public int CardBack = 0; public int SavedAvatarId = 0; public bool DebugMode = false; public bool UseOnlineServer = true; public string LastEmail = ""; public string LastPassword = ""; }
    public class Achievement { public string Name; public string Description; public int Target; public int Current; public bool Unlocked => Current >= Target; public Achievement(string n, string d, int t, int c) { Name = n; Description = d; Target = t; Current = c; } }

    public class ChatBubble { public string Text; public double Timer; public int SeatIndex; }
    public class UIButton { public string Text; public Rectangle Bounds; public Action OnClick; public UIButton(string t, Rectangle b, Action a) { Text = t; Bounds = b; OnClick = a; } }

    public class Card
    {
        public Suit Suit; public Rank Rank; public Rectangle SourceRect; public Rectangle Hitbox;
        public Vector2 CurrentPos; public Vector2 TargetPos;
        public static Rectangle CardBack = new Rectangle(857, 67, 40, 59);
        public double ShakeTimer = 0; public float OriginalX = 0;

        public Card(Suit s, Rank r, Vector2 startPos)
        {
            Suit = s; Rank = r; CurrentPos = startPos; TargetPos = startPos;
            int col = (Rank == Rank.Ace) ? 0 : (int)Rank - 1;
            SourceRect = new Rectangle(11 + (col * 65), 2 + ((int)Suit * 65), 41, 59);
            Hitbox = new Rectangle((int)CurrentPos.X, (int)CurrentPos.Y, 82, 118);
        }
        public void Update(GameTime gt)
        {
            if (ShakeTimer > 0) { ShakeTimer -= gt.ElapsedGameTime.TotalMilliseconds; float offset = (float)Math.Sin(ShakeTimer * 0.1) * 10f; CurrentPos.X = OriginalX + offset; if (ShakeTimer <= 0) CurrentPos.X = OriginalX; }
            else { CurrentPos = Vector2.Lerp(CurrentPos, TargetPos, 0.08f); OriginalX = CurrentPos.X; }
            Hitbox = new Rectangle((int)CurrentPos.X, (int)CurrentPos.Y, 82, 118);
        }
        public void Shake() { ShakeTimer = 500; OriginalX = TargetPos.X; }
    }

    public partial class Game1 : Game
    {
        private GraphicsDeviceManager _graphics; private SpriteBatch _spriteBatch; private SpriteFont _font; private Texture2D _pixel, _cardSheet, _titleScreen; private SoundEffect _sfxSnap, _sfxShuffle, _sfxPester;
        private Texture2D _achievementSheet;
        private GameState _state = GameState.Welcome;
        private GameStats _stats = new GameStats();
        private GameSettings _settings = new GameSettings();
        private NetManager _network = new NetManager();

        
 private bool _tableStickTheDealer = true; // server-provided table rule (online)
public int LocalPlayerIndex = 0;
        public string LoggedInName = "";
        public int LoggedInAvatar = 0;
        public string SessionID = "";
        public string[] PlayerNames = { "Seat 0", "Seat 1", "Seat 2", "Seat 3" };

        private int _selectedAvatar = 0; private string _regName = "", _regEmail = "", _regPass = ""; private int _activeInput = 0;
 private string _verifyCode = ""; private string _resetCode = ""; private string _resetNewPass = ""; private int _resetActiveInput = 0;
        private List<Card> _deck, _table = new List<Card>(); private List<Card>[] _hands = new List<Card>[4]; private List<UIButton> _uiButtons = new List<UIButton>();

        private Card _upCard;
        private Suit _trump = (Suit)(-1);
        private Suit _ledSuit = (Suit)(-1);
        private int[] _teamScore = new int[2], _tricksWon = new int[2];
        private int _dealer = 0, _turn = 0, _makerIdx = -1;
        private bool _isAlone = false, _showQuitConfirm = false, _showLogoutConfirm = false;

        private double _timer = 0, _lobbyRefreshTimer = 0, _heartbeatTimer = 0, _cutTimer = 0;
        private List<Card> _cutDeck = new List<Card>(); private int _cutIndex = 0; private Card _cutBlackJackCard = null; private List<int> _pendingDeck = null;
        private string _msg = "", _errorMsg = ""; private double _errorTimer = 0; private MouseState _lastMS;
        private Vector2[] _playerPos = { new Vector2(560, 520), new Vector2(40, 240), new Vector2(560, 20), new Vector2(1050, 240) };
        private Vector2 _centerPos = new Vector2(500, 230); private Rectangle _tableBox = new Rectangle(400, 180, 480, 200);
        private int _currentRoundId = 0;

        private int _godModeClicks = 0; private double _godModeTimer = 0; private Rectangle _logoRect = new Rectangle(15, 20, 200, 150); private bool _showHitboxes = false;
        private bool _attemptingAutoLogin = false; private bool _autoLoginFailed = false; private double _autoLoginTimer = 0; private double _autoLoginTotalTime = 0;

        private List<string> _chatLog = new List<string>(); private string _chatInput = ""; private bool _isChatting = false;
        private List<ChatBubble> _chatBubbles = new List<ChatBubble>();

        public Game1() { _graphics = new GraphicsDeviceManager(this); Content.RootDirectory = "Content"; IsMouseVisible = true; _graphics.PreferredBackBufferWidth = 1280; _graphics.PreferredBackBufferHeight = 720; Window.TextInput += OnTextInput; }

        public void SetState(GameState s) => _state = s;
        public void SetMessage(string s) => _msg = s;
 public void SetError(string s) { _errorMsg = s ?? ""; _errorTimer = 0; }

        // --- CORE GAME METHODS ---
        public void EnterWaitingRoom(int seat, int count) { LocalPlayerIndex = seat; _msg = $"WAITING FOR PLAYERS... ({count}/4)"; _state = GameState.Waiting; _hands[0].Clear(); _table.Clear(); }
        public void SyncRemoteBid(int pIdx, int action, int suit, bool alone) { _turn = pIdx; if (action == 0) Pass(false); else if (action == 1) OrderUp((Suit)suit, alone, false); else if (action == 2) CallTrump((Suit)suit, false); }
        public void SyncRemotePlay(int pIdx, int cardID) { if (pIdx == LocalPlayerIndex) return; PlayCard(pIdx, cardID, true); }
        public void ForceSyncTurn(int serverTurn) { if (_state == GameState.Playing && _turn != serverTurn) { _turn = serverTurn; _msg = $"RESYNCED! IT IS P{_turn}'S TURN."; _timer = 0; } }
        public async void HandleServerTrickWinner(int winner) { int roundIdAtStart = _currentRoundId; _msg = $"{PlayerNames[winner]} WON THE TRICK!"; await Task.Delay(1500); if (_currentRoundId != roundIdAtStart) return; _tricksWon[winner % 2]++; _turn = winner; _table.Clear(); _ledSuit = (Suit)(-1); _timer = 0; }
        public void UpdateServerScores(int team0, int team1) { if (LocalPlayerIndex % 2 == 0) { _teamScore[0] = team0; _teamScore[1] = team1; } else { _teamScore[0] = team1; _teamScore[1] = team0; } }
        public void HandleGameOver(int winningTeam) { _state = GameState.GameOver; bool weWon = (LocalPlayerIndex % 2) == winningTeam; _msg = weWon ? "VICTORY! YOUR TEAM WON!" : "DEFEAT! BETTER LUCK NEXT TIME."; }
        public void UpdateLocalStats(int w, int l, int t) { _stats.MultiPlayer.GamesWon = w; _stats.MultiPlayer.GamesLost = l; _stats.MultiPlayer.TricksWon = t; SaveData(); }
        public void ReceiveChat(string name, string text) { _chatLog.Add($"{name}: {text}"); if (_chatLog.Count > 8) _chatLog.RemoveAt(0); }
        public void AbortOnlineGame(string quitterName = "A PLAYER") { if (IsGameActive() || _state == GameState.SelectingDealer || _state == GameState.DealerCutConfirmed) { _state = GameState.GameAborted; _msg = $"{quitterName.ToUpper()} RAGE QUIT! GAME OVER."; if (_settings.SoundEnabled && _sfxPester != null) _sfxPester.Play(); } else if (_state == GameState.Waiting) { _msg = $"{quitterName} LEFT THE TABLE."; } }
        public void TriggerCardShake(int cardId) { foreach (var c in _hands[LocalPlayerIndex]) { int myId = (int)c.Suit * 6 + ((int)c.Rank - 9); if (myId == cardId) { c.Shake(); if (_settings.SoundEnabled && _sfxPester != null) _sfxPester.Play(); return; } } }
        public void ShowChatBubble(string name, string text) { for (int i = 0; i < 4; i++) { if (PlayerNames[i] == name) { _chatBubbles.Add(new ChatBubble { Text = text, Timer = 4000, SeatIndex = i }); return; } } }

        public void StartOnlineGame(int dealerIndex, List<int> cutIds, List<int> handIds, List<string> names = null, bool stickDealer = true)
        {
 			_tableStickTheDealer = stickDealer;
            _dealer = dealerIndex; _showQuitConfirm = false; _pendingDeck = handIds;
            if (names != null && names.Count == 4) PlayerNames = names.ToArray();
            if (cutIds != null && cutIds.Count > 0) { ResetGame(); SetupVisualCut(cutIds); }
            else { ResetGamePartial(); StartNewRound(handIds); }
        }

        private bool IsValidMove(int pIdx, Card c) { if (_table.Count == 0) return true; bool hasS = _hands[pIdx].Any(x => GetActualSuit(x, _trump) == _ledSuit); return !hasS || GetActualSuit(c, _trump) == _ledSuit; }
        public static Suit GetActualSuit(Card c, Suit t) => (c.Rank == Rank.Jack && IsLeftBower(c, t)) ? t : c.Suit;
        public static bool IsLeftBower(Card c, Suit t) { if (c.Rank != Rank.Jack) return false; if (t == Suit.Spades) return c.Suit == Suit.Clubs; if (t == Suit.Clubs) return c.Suit == Suit.Spades; if (t == Suit.Hearts) return c.Suit == Suit.Diamonds; if (t == Suit.Diamonds) return c.Suit == Suit.Hearts; return false; }
        private void SortHand(int pIdx) { if (_hands[pIdx].Count == 0) return; bool ta = (_state == GameState.Playing || _state == GameState.Discarding); _hands[pIdx] = _hands[pIdx].OrderByDescending(c => { if (ta && GetActualSuit(c, _trump) == _trump) return 100; return (int)GetActualSuit(c, ta ? _trump : Suit.Spades); }).ThenByDescending(c => { if (ta && IsLeftBower(c, _trump)) return 100; return (int)c.Rank; }).ToList(); UpdateHandTargets(pIdx); }
        private void ResetGame() { _teamScore[0] = 0; _teamScore[1] = 0; _tricksWon[0] = 0; _tricksWon[1] = 0; _chatLog.Clear(); _chatBubbles.Clear(); }
        private void ResetGamePartial() { _tricksWon[0] = 0; _tricksWon[1] = 0; }

        private void SetupVisualCut(List<int> cutIds) { _state = GameState.SelectingDealer; _cutDeck = new List<Card>(); _cutIndex = 0; _cutTimer = 0; _cutBlackJackCard = null; foreach (int id in cutIds) { int suitIdx = id / 6; int rankIdx = id % 6; _cutDeck.Add(new Card((Suit)suitIdx, (Rank)(rankIdx + 9), _centerPos)); } }
        private void StartNewRound(List<int> deckIds = null) { _currentRoundId++; _timer = 0; _deck = new List<Card>(); _trump = (Suit)(-1); if (deckIds != null) { foreach (int id in deckIds) { int suitIdx = id / 6; int rankIdx = id % 6; _deck.Add(new Card((Suit)suitIdx, (Rank)(rankIdx + 9), _centerPos)); } } else { foreach (Suit s in Enum.GetValues(typeof(Suit))) foreach (Rank r in Enum.GetValues(typeof(Rank))) _deck.Add(new Card(s, r, _centerPos)); Random rng = new Random(); _deck = _deck.OrderBy(x => rng.Next()).ToList(); } foreach (var h in _hands) h.Clear(); _table.Clear(); _upCard = null; _tricksWon[0] = 0; _tricksWon[1] = 0; _msg = "DEALING..."; _state = GameState.Dealing; _makerIdx = -1; _ledSuit = (Suit)(-1); }
        private bool IsGameActive() => _state == GameState.Dealing || _state == GameState.Bidding1 || _state == GameState.Bidding2 || _state == GameState.Playing || _state == GameState.Discarding;

        protected override void Initialize() { for (int i = 0; i < 4; i++) _hands[i] = new List<Card>(); LoadData(); if (!string.IsNullOrEmpty(_settings.LastEmail) && !string.IsNullOrEmpty(_settings.LastPassword)) { _attemptingAutoLogin = true; _autoLoginFailed = false; _autoLoginTotalTime = 0; } base.Initialize(); }
        protected override void LoadContent() { _spriteBatch = new SpriteBatch(GraphicsDevice); _font = Content.Load<SpriteFont>("ScoreFont"); _pixel = new Texture2D(GraphicsDevice, 1, 1); _pixel.SetData(new[] { Color.White }); _cardSheet = Content.Load<Texture2D>("cardsLarge_tilemap"); try { _achievementSheet = Content.Load<Texture2D>("achievements_sheet"); } catch { } try { _titleScreen = Content.Load<Texture2D>("LOGO-EuchredKing"); } catch { } try { _sfxSnap = Content.Load<SoundEffect>("card_snap"); _sfxShuffle = Content.Load<SoundEffect>("shuffle"); } catch { } }
        private void OnTextInput(object sender, TextInputEventArgs e)
 {
  if (!IsActive) return;

  // Lobby chat typing
  if (_isChatting || _state == GameState.Lobby)
  {
   if (e.Key == Keys.Enter)
   {
    if (!string.IsNullOrWhiteSpace(_chatInput))
    {
     _network.SendChat(_chatInput);
     _chatInput = "";
    }
    _isChatting = false;
    return;
   }

   if (e.Key == Keys.Back && _chatInput.Length > 0)
    _chatInput = _chatInput.Substring(0, _chatInput.Length - 1);
   else if (_font.Characters.Contains(e.Character))
    _chatInput += e.Character;

   return;
  }

  // Enter starts chat during a game
  if (IsGameActive() && e.Key == Keys.Enter)
  {
   _isChatting = true;
   return;
  }

  // Auth screens (Login / Verify / Forgot / Reset)
  if (_state == GameState.VerifyEmail)
  {
   if (e.Key == Keys.Enter) { _network.SendVerifyEmail(_regEmail, _verifyCode); return; }
   if (e.Key == Keys.Back && _verifyCode.Length > 0) _verifyCode = _verifyCode.Substring(0, _verifyCode.Length - 1);
   else if (char.IsDigit(e.Character) && _verifyCode.Length < 6) _verifyCode += e.Character;
   return;
  }

  if (_state == GameState.ForgotPassword)
  {
   if (e.Key == Keys.Enter) { _network.SendRequestPasswordReset(_regEmail); return; }
   if (e.Key == Keys.Back && _regEmail.Length > 0) _regEmail = _regEmail.Substring(0, _regEmail.Length - 1);
   else if (_font.Characters.Contains(e.Character)) _regEmail += e.Character;
   return;
  }

  if (_state == GameState.ResetPassword)
  {
   if (e.Key == Keys.Enter) { _network.SendResetPasswordConfirm(_regEmail, _resetCode, _resetNewPass); return; }
   if (e.Key == Keys.Tab) { _resetActiveInput = (_resetActiveInput + 1) % 2; return; }

   if (e.Key == Keys.Back)
   {
    if (_resetActiveInput == 0 && _resetCode.Length > 0) _resetCode = _resetCode.Substring(0, _resetCode.Length - 1);
    if (_resetActiveInput == 1 && _resetNewPass.Length > 0) _resetNewPass = _resetNewPass.Substring(0, _resetNewPass.Length - 1);
    return;
   }

   if (_resetActiveInput == 0)
   {
    if (char.IsDigit(e.Character) && _resetCode.Length < 6) _resetCode += e.Character;
   }
   else
   {
    if (_font.Characters.Contains(e.Character)) _resetNewPass += e.Character;
   }
   return;
  }

  // Login screen inputs
  if (_state != GameState.Login) return;

  if (e.Key == Keys.Enter)
  {
   if (_regName.Length > 0) _network.SendRegister(_regName, _regEmail, _regPass, _selectedAvatar);
   else _network.SendLogin(_regEmail, _regPass);
   return;
  }

  if (e.Key == Keys.Back)
  {
   if (_activeInput == 0 && _regName.Length > 0) _regName = _regName.Substring(0, _regName.Length - 1);
   if (_activeInput == 1 && _regEmail.Length > 0) _regEmail = _regEmail.Substring(0, _regEmail.Length - 1);
   if (_activeInput == 2 && _regPass.Length > 0) _regPass = _regPass.Substring(0, _regPass.Length - 1);
  }
  else if (e.Key == Keys.Tab) _activeInput = (_activeInput + 1) % 3;
  else if (_font.Characters.Contains(e.Character))
  {
   if (_activeInput == 0) _regName += e.Character;
   if (_activeInput == 1) _regEmail += e.Character;
   if (_activeInput == 2) _regPass += e.Character;
  }
 }

        private void LoadData() { try { if (File.Exists("stats.json")) _stats = JsonSerializer.Deserialize<GameStats>(File.ReadAllText("stats.json")); } catch { } try { if (File.Exists("settings.json")) _settings = JsonSerializer.Deserialize<GameSettings>(File.ReadAllText("settings.json")); } catch { } }
        private void SaveData() { try { File.WriteAllText("stats.json", JsonSerializer.Serialize(_stats)); File.WriteAllText("settings.json", JsonSerializer.Serialize(_settings)); } catch { } }

        protected override void Update(GameTime gameTime)
        {
            MouseState ms = Mouse.GetState(); KeyboardState ks = Keyboard.GetState();
            if (ks.IsKeyDown(Keys.F1)) _showHitboxes = !_showHitboxes;
            if (!IsActive) ms = new MouseState(ms.X, ms.Y, 0, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);

            _network.Update(this);
            if (_network.IsConnected) { _heartbeatTimer += gameTime.ElapsedGameTime.TotalMilliseconds; if (_heartbeatTimer > 2000) { _heartbeatTimer = 0; _network.SendHeartbeat(_state == GameState.Lobby ? "Lobby" : "GameTable"); } }
            foreach (var hand in _hands) foreach (var c in hand) c.Update(gameTime);
            foreach (var c in _table) c.Update(gameTime); if (_upCard != null) _upCard.Update(gameTime);
            if (_state == GameState.SelectingDealer) { foreach (var c in _cutDeck) c.Update(gameTime); UpdateSelectingDealer(gameTime); }
            if (_state == GameState.Lobby && (_lobbyRefreshTimer += gameTime.ElapsedGameTime.TotalMilliseconds) > 1000) { _network.RequestTableList(); _lobbyRefreshTimer = 0; }
            if (!string.IsNullOrEmpty(_errorMsg)) { _errorTimer += gameTime.ElapsedGameTime.TotalMilliseconds; if (_errorTimer > 2000) { _errorMsg = ""; _errorTimer = 0; } }
            for (int i = _chatBubbles.Count - 1; i >= 0; i--) { _chatBubbles[i].Timer -= gameTime.ElapsedGameTime.TotalMilliseconds; if (_chatBubbles[i].Timer <= 0) _chatBubbles.RemoveAt(i); }

            if (_attemptingAutoLogin) { if (ms.LeftButton == ButtonState.Pressed) { _attemptingAutoLogin = false; _autoLoginFailed = true; } _autoLoginTotalTime += gameTime.ElapsedGameTime.TotalMilliseconds; if (!string.IsNullOrEmpty(LoggedInName)) { _attemptingAutoLogin = false; _autoLoginTotalTime = 0; } else if (_autoLoginTotalTime > 10000) { _attemptingAutoLogin = false; _autoLoginFailed = true; _autoLoginTotalTime = 0; } else { _autoLoginTimer += gameTime.ElapsedGameTime.TotalMilliseconds; if (_autoLoginTimer > 1000) { if (!_network.IsConnected) { string host = _settings.UseOnlineServer ? "play.euchredking.com" : "127.0.0.1"; _network.Connect(host); } else { _network.SendLogin(_settings.LastEmail, _settings.LastPassword); } _autoLoginTimer = 0; } } }
            if (_state == GameState.Playing) { if (_turn == LocalPlayerIndex) { if (string.IsNullOrEmpty(_errorMsg)) _msg = "IT'S YOUR TURN! PLAY A CARD."; _timer = 0; } else { string waiter = (PlayerNames != null) ? PlayerNames[_turn] : $"P{_turn}"; _msg = $"WAITING FOR {waiter}..."; _timer += gameTime.ElapsedGameTime.TotalMilliseconds; if (_timer > 5000) { _timer = 0; _network.RequestResync(); } } }
            if (_showQuitConfirm) { HandleQuitUI(ms); return; }
            if (_showLogoutConfirm) { HandleLogoutUI(ms); return; }

            switch (_state)
            {
                case GameState.Welcome: UpdateWelcomeUI(ms, gameTime); break;
                case GameState.Settings: UpdateSettingsUI(ms); break;
                case GameState.Achievements: UpdateAchievementsUI(ms); break;
                case GameState.Statistics: UpdateStatisticsUI(ms); break;
                case GameState.Help: UpdateHelpUI(ms); break;
                case GameState.Login: UpdateLoginUI(ms); break;
 case GameState.VerifyEmail: UpdateVerifyEmailUI(ms); break;
 case GameState.ForgotPassword: UpdateForgotPasswordUI(ms); break;
 case GameState.ResetPassword: UpdateResetPasswordUI(ms); break;
                case GameState.Admin: UpdateAdminUI(ms); break;
                case GameState.Lobby: UpdateLobbyUI(ms); break;
                case GameState.Waiting: UpdateWaitingUI(ms); break;
                case GameState.DealerCutConfirmed: UpdateCutConfirmedUI(ms); break;
                case GameState.GameAborted: UpdateAbortedUI(ms); break;
                case GameState.GameOver: UpdateGameOverUI(ms); break;
                case GameState.Dealing: UpdateDealing(gameTime); break;
                case GameState.Bidding1: UpdateBidding(ms, gameTime); break;
                case GameState.Bidding2: UpdateBidding(ms, gameTime); break;
                case GameState.Discarding: HandleMouseInput(ms); break;
                case GameState.Playing: if (_turn == LocalPlayerIndex && !_isChatting) HandleMouseInput(ms); break;
            }
            if (IsGameActive() && !_isChatting && ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) if (new Rectangle(1150, 10, 100, 40).Contains(ms.Position)) _showQuitConfirm = true;
            _lastMS = ms; base.Update(gameTime);
        }

        Rectangle _btnSingle = new Rectangle(340, 330, 220, 320); Rectangle _btnMulti = new Rectangle(700, 330, 220, 320); Rectangle _btnStats = new Rectangle(150, 330, 130, 130); Rectangle _btnAchieve = new Rectangle(150, 530, 130, 130); Rectangle _btnHelp = new Rectangle(1030, 330, 130, 130); Rectangle _btnOptions = new Rectangle(1030, 510, 130, 130);

        private void UpdateWelcomeUI(MouseState ms, GameTime gameTime) { if (_godModeClicks > 0) { _godModeTimer += gameTime.ElapsedGameTime.TotalSeconds; if (_godModeTimer > 4.0) { _godModeClicks = 0; _godModeTimer = 0; } } if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) { if (_logoRect.Contains(ms.Position)) { _godModeClicks++; if (_godModeClicks >= 4) { _state = GameState.Admin; _godModeClicks = 0; _godModeTimer = 0; } return; } if (_btnSingle.Contains(ms.Position)) { LocalPlayerIndex = 0; ResetGame(); StartNewRound(); } if (_btnMulti.Contains(ms.Position)) { if (_network.IsConnected && !string.IsNullOrEmpty(LoggedInName)) { _state = GameState.Lobby; } else { string host = _settings.UseOnlineServer ? "play.euchredking.com" : "127.0.0.1"; _network.Connect(host); _state = GameState.Login; } } if (_btnStats.Contains(ms.Position)) _state = GameState.Statistics; if (_btnAchieve.Contains(ms.Position)) _state = GameState.Achievements; if (_btnHelp.Contains(ms.Position)) _state = GameState.Help; if (_btnOptions.Contains(ms.Position)) _state = GameState.Settings; } }
        private void UpdateLobbyUI(MouseState ms) { _uiButtons.Clear(); for (int i = 0; i < 20; i++) { int col = i % 4; int row = i / 4; int x = 160 + (col * 250); int y = 120 + (row * 100); int count = _network.TableCounts[i]; int tid = i; _uiButtons.Add(new UIButton($"TABLE {i + 1}\n({count}/4)", new Rectangle(x, y, 220, 80), () => { if (count < 4) _network.JoinTable(tid); })); } _uiButtons.Add(new UIButton("EXIT TO MAIN MENU", new Rectangle(40, 650, 200, 40), () => _state = GameState.Welcome)); if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke(); }
        private void UpdateGameOverUI(MouseState ms) { _uiButtons.Clear(); _uiButtons.Add(new UIButton("RETURN TO LOBBY", new Rectangle(500, 400, 280, 60), () => { _state = GameState.Lobby; _network.RequestTableList(); _network.SendLeaveTable(); })); if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke(); }
        private void UpdateWaitingUI(MouseState ms) { _uiButtons.Clear(); _uiButtons.Add(new UIButton("LEAVE TABLE", new Rectangle(440, 600, 400, 50), () => { _network.SendLeaveTable(); _state = GameState.Welcome; _network.RequestTableList(); })); if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke(); }

        private void UpdateSelectingDealer(GameTime gt)
        {
            if (_cutDeck == null || _cutDeck.Count == 0) return;
            if ((_cutTimer += gt.ElapsedGameTime.TotalMilliseconds) > 200)
            {
                _cutTimer = 0;
                if (_cutIndex < _cutDeck.Count)
                {
                    Card c = _cutDeck[_cutIndex];
                    int pIdx = _cutIndex % 4;
                    int vPos = (pIdx - LocalPlayerIndex + 4) % 4;
                    if (c.Rank == Rank.Jack && (c.Suit == Suit.Spades || c.Suit == Suit.Clubs))
                    {
                        _cutBlackJackCard = c;
                        c.TargetPos = _playerPos[vPos];
                        if (_settings.SoundEnabled && _sfxSnap != null) _sfxSnap.Play();
                        _state = GameState.DealerCutConfirmed;
                    }
                    else
                    {
                        c.TargetPos = _playerPos[vPos];
                        if (_settings.SoundEnabled && _sfxShuffle != null) _sfxShuffle.Play();
                        _cutIndex++;
                    }
                }
            }
        }

        private void UpdateDealing(GameTime gt) { if (_deck == null || _deck.Count < 20) return; int delay = _settings.Speed == GameSpeed.Fast ? 20 : (_settings.Speed == GameSpeed.Slow ? 300 : 100); if ((_timer += gt.ElapsedGameTime.TotalMilliseconds) > delay) { _timer = 0; int dc = _hands.Sum(h => h.Count); if (dc < 20) { int t = dc % 4; _hands[t].Add(_deck[dc]); UpdateHandTargets(t); if (_settings.SoundEnabled && _sfxShuffle != null) _sfxShuffle.Play(); } else { _upCard = _deck[20]; _upCard.TargetPos = new Vector2(600, 240); _state = GameState.Bidding1; _msg = ""; _turn = (_dealer + 1) % 4; for (int i = 0; i < 4; i++) SortHand(i); } } }
        private void UpdateBidding(MouseState ms, GameTime gt) { _uiButtons.Clear(); if (_turn == LocalPlayerIndex) { if (_state == GameState.Bidding1) { _uiButtons.Add(new UIButton("ORDER UP", new Rectangle(300, 440, 150, 40), () => OrderUp(_upCard.Suit, false, true))); _uiButtons.Add(new UIButton("ALONE", new Rectangle(460, 440, 150, 40), () => OrderUp(_upCard.Suit, true, true))); _uiButtons.Add(new UIButton("PASS", new Rectangle(620, 440, 150, 40), () => Pass(true))); } else { _uiButtons.Add(new UIButton("S", new Rectangle(350, 440, 50, 40), () => CallTrump(Suit.Spades, true))); _uiButtons.Add(new UIButton("H", new Rectangle(410, 440, 50, 40), () => CallTrump(Suit.Hearts, true))); _uiButtons.Add(new UIButton("C", new Rectangle(470, 440, 50, 40), () => CallTrump(Suit.Clubs, true))); _uiButtons.Add(new UIButton("D", new Rectangle(530, 440, 50, 40), () => CallTrump(Suit.Diamonds, true))); bool stickRule = _network.IsConnected ? _tableStickTheDealer : _settings.StickTheDealer; if (!(stickRule && LocalPlayerIndex == _dealer)) _uiButtons.Add(new UIButton("PASS", new Rectangle(600, 440, 150, 40), () => Pass(true))); else _msg = "STICK THE DEALER! CALL IT."; } if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke(); } }
        private void UpdateCutConfirmedUI(MouseState ms) { _uiButtons.Clear(); _uiButtons.Add(new UIButton("START ROUND", new Rectangle(500, 400, 280, 60), () => StartNewRound(_pendingDeck))); if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke(); }
        private void UpdateAbortedUI(MouseState ms) { _uiButtons.Clear(); _uiButtons.Add(new UIButton("RETURN TO LOBBY", new Rectangle(500, 400, 280, 60), () => { _state = GameState.Lobby; _network.RequestTableList(); })); if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke(); }
        private void UpdateHelpUI(MouseState ms) { _uiButtons.Clear(); _uiButtons.Add(new UIButton("BACK", new Rectangle(540, 600, 200, 50), () => _state = GameState.Welcome)); if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke(); }

        private void UpdateHandTargets(int pIdx) { int vPos = (pIdx - LocalPlayerIndex + 4) % 4; int sp = (vPos == 0) ? 90 : 20; Vector2 off = (vPos == 1 || vPos == 3) ? new Vector2(0, 40) : (vPos == 0 ? new Vector2(-220, 40) : new Vector2(-60, 40)); for (int i = 0; i < _hands[pIdx].Count; i++) _hands[pIdx][i].TargetPos = _playerPos[vPos] + off + new Vector2(i * sp, 40); }

        private void HandleMouseInput(MouseState ms)
        {
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released)
            {
                // Iterate BACKWARDS to hit the top card first
                for (int i = _hands[LocalPlayerIndex].Count - 1; i >= 0; i--)
                {
                    if (_hands[LocalPlayerIndex][i].Hitbox.Contains(ms.Position))
                    {
                        if (_state == GameState.Discarding) PlayCard(LocalPlayerIndex, i, false);
                        else
                        {
                            if (IsValidMove(LocalPlayerIndex, _hands[LocalPlayerIndex][i])) PlayCard(LocalPlayerIndex, i, false);
                            else
                            {
                                _errorMsg = $"MUST FOLLOW {_ledSuit}!"; _errorTimer = 0;
                                _hands[LocalPlayerIndex][i].Shake();
                                if (_settings.SoundEnabled && _sfxPester != null) _sfxPester.Play();
                            }
                        }
                        break;
                    }
                }
            }
        }

        private void HandleQuitUI(MouseState ms) { _uiButtons.Clear(); _uiButtons.Add(new UIButton("YES (QUIT)", new Rectangle(500, 350, 100, 50), () => { _state = GameState.Welcome; _showQuitConfirm = false; _network.SendLeaveTable(); })); _uiButtons.Add(new UIButton("NO", new Rectangle(620, 350, 100, 50), () => _showQuitConfirm = false)); if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke(); _lastMS = ms; }

        // --- DRAW METHODS ---
        // IMPORTANT: DrawMenuScreen and DrawDebugBox MUST be here because they are helpers used by both files.
        private void DrawMenuScreen(string title)
        {
            _spriteBatch.DrawString(_font, title, new Vector2(500, 100), Color.Cyan);
            foreach (var btn in _uiButtons)
            {
                _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkGreen);
                _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White);
            }
        }

        private void DrawDebugBox(Rectangle r, Color c)
        {
            _spriteBatch.Draw(_pixel, new Rectangle(r.X, r.Y, r.Width, 2), c);
            _spriteBatch.Draw(_pixel, new Rectangle(r.X, r.Y + r.Height - 2, r.Width, 2), c);
            _spriteBatch.Draw(_pixel, new Rectangle(r.X, r.Y, 2, r.Height), c);
            _spriteBatch.Draw(_pixel, new Rectangle(r.X + r.Width - 2, r.Y, 2, r.Height), c);
        }

        // --- ORDER & PLAY METHODS ---
        private void OrderUp(Suit s, bool alone, bool broadcast)
        {
            if (broadcast) _network.SendBid(LocalPlayerIndex, 1, (int)s, alone);
            _trump = s;
            _makerIdx = _turn;
            _isAlone = alone;
            string dn = (_dealer == LocalPlayerIndex) ? "YOU" : $"{PlayerNames[_dealer]}";
            _msg = $"{PlayerNames[_turn]} ORDERED UP {s}! {dn} MUST DISCARD.";
            _state = GameState.Discarding;

            if (LocalPlayerIndex == _dealer)
            {
                if (_upCard != null)
                {
                    _hands[LocalPlayerIndex].Add(_upCard);
                    _upCard = null;
                    UpdateHandTargets(LocalPlayerIndex);
                }
                _msg = "CLICK A CARD TO DISCARD IT.";
            }
            else
            {
                _msg = $"WAITING FOR {dn} TO DISCARD...";
            }
        }

        private void CallTrump(Suit s, bool broadcast)
        {
            if (broadcast) _network.SendBid(LocalPlayerIndex, 2, (int)s, false);
            _trump = s;
            _makerIdx = _turn;
            _isAlone = false;
            StartPlaying();
        }

        private void Pass(bool broadcast)
        {
            if (broadcast) _network.SendBid(LocalPlayerIndex, 0, 0, false);
            _turn = (_turn + 1) % 4;
            if (_turn == (_dealer + 1) % 4)
            {
                if (_state == GameState.Bidding1) _state = GameState.Bidding2;
                else if (LocalPlayerIndex == _dealer) _network.SendRedeal();
            }
            _timer = 0;
        }

        private void StartPlaying()
        {
            _state = GameState.Playing;
            _upCard = null;
            _turn = (_dealer + 1) % 4;
            string sn = (_turn == LocalPlayerIndex) ? "YOU" : $"{PlayerNames[_turn]}";
            _msg = $"TRUMP IS {_trump}. {sn} LEADS.";
            if (_isAlone)
            {
                int pIdx = (_makerIdx + 2) % 4;
                _hands[pIdx].Clear();
                if (_turn == pIdx) _turn = (_turn + 1) % 4;
            }
            for (int i = 0; i < 4; i++) SortHand(i);
        }

        private void PlayCard(int pIdx, int indexOrID, bool isRemote)
        {
            Card c = null;
            int handIndex = -1;

            if (!isRemote)
            {
                handIndex = indexOrID;
                if (handIndex < 0 || handIndex >= _hands[pIdx].Count) return;
                c = _hands[pIdx][handIndex];
                int cardID = (int)c.Suit * 6 + ((int)c.Rank - 9);
                if (_network.IsConnected) _network.SendCardPlay(pIdx, cardID);
            }
            else
            {
                int targetID = indexOrID;
                c = _hands[pIdx].FirstOrDefault(x => ((int)x.Suit * 6 + ((int)x.Rank - 9)) == targetID);
                if (c == null) return;
                handIndex = _hands[pIdx].IndexOf(c);
            }

            if (_state == GameState.Discarding)
            {
                if (pIdx == _dealer)
                {
                    _hands[pIdx].RemoveAt(handIndex);
                    UpdateHandTargets(pIdx);
                }
                StartPlaying();
                return;
            }

            int limit = _isAlone ? 3 : 4;
            if (_table.Count >= limit) return;
            if (_table.Count == 0) _ledSuit = GetActualSuit(c, _trump);

            c.TargetPos = _centerPos + new Vector2(_table.Count * 45, 0);
            _table.Add(c);
            _hands[pIdx].RemoveAt(handIndex);
            UpdateHandTargets(pIdx);

            if (_table.Count < limit)
            {
                _turn = (_turn + 1) % 4;
                if (_isAlone && _turn == (_makerIdx + 2) % 4) _turn = (_turn + 1) % 4;
            }

            if (_settings.SoundEnabled && _sfxSnap != null) _sfxSnap.Play();
            _timer = 0;
            _errorMsg = "";
        }

        protected override void Draw(GameTime gameTime)
        {
            GraphicsDevice.Clear(Color.Black); _spriteBatch.Begin();

            if (_state == GameState.Welcome && _titleScreen != null) _spriteBatch.Draw(_titleScreen, new Rectangle(0, 0, 1280, 720), Color.White);
            else if (_state == GameState.Achievements) _spriteBatch.Draw(_pixel, new Rectangle(0, 0, 1280, 720), Color.Black);
            else _spriteBatch.Draw(_pixel, new Rectangle(0, 0, 1280, 720), new Color(20, 80, 40));

            if (_showHitboxes && _state == GameState.Welcome) { DrawDebugBox(_logoRect, Color.Yellow); DrawDebugBox(_btnSingle, Color.Red); DrawDebugBox(_btnMulti, Color.Blue); DrawDebugBox(_btnStats, Color.Lime); DrawDebugBox(_btnAchieve, Color.Magenta); DrawDebugBox(_btnHelp, Color.Cyan); DrawDebugBox(_btnOptions, Color.Orange); }

            if (IsGameActive()) { _spriteBatch.Draw(_pixel, _tableBox, new Color(10, 50, 20)); Rectangle qb = new Rectangle(1150, 10, 100, 40); _spriteBatch.Draw(_pixel, qb, Color.Red); _spriteBatch.DrawString(_font, "QUIT", new Vector2(1165, 20), Color.White); }

            if (_state == GameState.Login) DrawLoginScreen();
 else if (_state == GameState.VerifyEmail) DrawVerifyEmailScreen();
 else if (_state == GameState.ForgotPassword) DrawForgotPasswordScreen();
 else if (_state == GameState.ResetPassword) DrawResetPasswordScreen();
            else if (_state == GameState.Admin) DrawAdminScreen();
            else if (_state == GameState.Settings) DrawSettingsScreen();
            else if (_state == GameState.Achievements) DrawAchievementsScreen();
            else if (_state == GameState.Help)
 {
 DrawMenuScreen("HELP & RULES");
 _spriteBatch.DrawString(_font, " Goal: reach 10 points by taking tricks and winning hands.", new Vector2(250, 220), Color.White);
 _spriteBatch.DrawString(_font, " Bidding: order up the upcard (round 1) or call another suit (round 2).", new Vector2(250, 255), Color.White);
 _spriteBatch.DrawString(_font, " Multiplayer: log in - Lobby - join a table. Follow suit if you can!", new Vector2(250, 290), Color.White);
 }
            else if (_state == GameState.Statistics) DrawStatisticsScreen();
            else if (_state == GameState.Lobby)
            {
                _spriteBatch.Draw(_pixel, new Rectangle(0, 0, 1280, 720), new Color(0, 0, 0, 150));
                _spriteBatch.DrawString(_font, "MULTIPLAYER LOBBY", new Vector2(400, 50), Color.Gold);
                foreach (var b in _uiButtons)
                {
                    if (b.Text.Contains("EXIT")) { _spriteBatch.Draw(_pixel, b.Bounds, Color.DarkRed); _spriteBatch.DrawString(_font, b.Text, new Vector2(b.Bounds.X + 10, b.Bounds.Y + 10), Color.White); continue; }
                    bool isFull = b.Text.Contains("(4/4)");
                    int count = 0; try { count = int.Parse(b.Text.Split('(')[1].Split('/')[0]); } catch { }
                    Color tableColor = isFull ? new Color(60, 0, 0) : (b.Bounds.Contains(Mouse.GetState().Position) ? new Color(0, 100, 0) : new Color(0, 60, 0));
                    Color borderColor = isFull ? Color.Red : Color.Gold;
                    _spriteBatch.Draw(_pixel, b.Bounds, tableColor); DrawDebugBox(b.Bounds, borderColor);
                    string tName = b.Text.Split('\n')[0]; _spriteBatch.DrawString(_font, tName, new Vector2(b.Bounds.X + 60, b.Bounds.Y + 10), Color.White);
                    Rectangle cardIcon = Card.CardBack; float scale = 0.5f; int cw = (int)(40 * scale); int ch = (int)(59 * scale);
                    int cx = b.Bounds.X + 110; int cy = b.Bounds.Y + 50;
                    if (count >= 1) _spriteBatch.Draw(_cardSheet, new Rectangle(cx - (cw / 2), cy - 30, cw, ch), cardIcon, Color.White); else DrawDebugBox(new Rectangle(cx - (cw / 2), cy - 30, cw, ch), Color.DarkGray);
                    if (count >= 2) _spriteBatch.Draw(_cardSheet, new Rectangle(cx - 40, cy - (ch / 2), cw, ch), cardIcon, Color.White); else DrawDebugBox(new Rectangle(cx - 40, cy - (ch / 2), cw, ch), Color.DarkGray);
                    if (count >= 3) _spriteBatch.Draw(_cardSheet, new Rectangle(cx + 10, cy - (ch / 2), cw, ch), cardIcon, Color.White); else DrawDebugBox(new Rectangle(cx + 10, cy - (ch / 2), cw, ch), Color.DarkGray);
                    if (count >= 4) _spriteBatch.Draw(_cardSheet, new Rectangle(cx - (cw / 2), cy + 10, cw, ch), cardIcon, Color.White); else DrawDebugBox(new Rectangle(cx - (cw / 2), cy + 10, cw, ch), Color.DarkGray);
                }
                int chatY = 600; foreach (var line in _chatLog) { _spriteBatch.DrawString(_font, line, new Vector2(20, chatY), Color.Cyan); chatY += 20; }
                _spriteBatch.Draw(_pixel, new Rectangle(10, 680, 400, 30), Color.DarkBlue);
                _spriteBatch.DrawString(_font, "LOBBY CHAT > " + _chatInput + "_", new Vector2(20, 685), Color.White);
            }
            else if (_state == GameState.SelectingDealer || _state == GameState.DealerCutConfirmed) { _spriteBatch.DrawString(_font, "CUTTING FOR DEAL...", new Vector2(500, 100), Color.Cyan); for (int i = 0; i <= _cutIndex && i < _cutDeck.Count; i++) _spriteBatch.Draw(_cardSheet, _cutDeck[i].Hitbox, _cutDeck[i].SourceRect, Color.White); if (_state == GameState.DealerCutConfirmed) { string dn = (_dealer == LocalPlayerIndex) ? "YOU HAVE" : $"{PlayerNames[_dealer]} HAS"; _spriteBatch.DrawString(_font, $"{dn} THE BLACK JACK!", new Vector2(400, 150), Color.Gold); foreach (var b in _uiButtons) { _spriteBatch.Draw(_pixel, b.Bounds, Color.Green); _spriteBatch.DrawString(_font, b.Text, new Vector2(b.Bounds.X + 20, b.Bounds.Y + 20), Color.White); } } }
            else if (_state == GameState.GameAborted || _state == GameState.GameOver) { string title = (_state == GameState.GameOver) ? "GAME OVER" : "GAME ABORTED"; Color tColor = (_state == GameState.GameOver) ? Color.Gold : Color.Red; _spriteBatch.DrawString(_font, title, new Vector2(500, 100), tColor); _spriteBatch.DrawString(_font, _msg, new Vector2(400, 200), Color.White); foreach (var b in _uiButtons) { _spriteBatch.Draw(_pixel, b.Bounds, Color.Blue); _spriteBatch.DrawString(_font, b.Text, new Vector2(b.Bounds.X + 20, b.Bounds.Y + 20), Color.White); } }
            else if (_state == GameState.Welcome) { if (!string.IsNullOrEmpty(LoggedInName)) { _spriteBatch.DrawString(_font, $"LOGGED IN AS: {LoggedInName.ToUpper()}", new Vector2(500, 680), Color.Gold); } else if (_msg.Contains("UNABLE TO CONNECT")) { _spriteBatch.DrawString(_font, _msg, new Vector2(400, 680), Color.Red); } else if (_attemptingAutoLogin) { _spriteBatch.DrawString(_font, "AUTO-LOGGING IN...", new Vector2(550, 680), Color.Yellow); } }
            else
            {
                _spriteBatch.DrawString(_font, $"US: {_teamScore[0]} | THEM: {_teamScore[1]}", new Vector2(50, 20), Color.White);
                _spriteBatch.DrawString(_font, _msg, new Vector2(450, 240), Color.Yellow);
                if (!string.IsNullOrEmpty(_errorMsg)) _spriteBatch.DrawString(_font, _errorMsg, new Vector2(500, 400), Color.Red);
                if (IsGameActive() && _state != GameState.Dealing && _state != GameState.Bidding1 && _trump != (Suit)(-1)) _spriteBatch.DrawString(_font, $"TRUMP: {_trump}", new Vector2(550, 20), Color.Gold);

                if (_state == GameState.Waiting) { _spriteBatch.DrawString(_font, "SEATED. WAITING FOR PLAYERS...", new Vector2(400, 300), Color.White); foreach (var b in _uiButtons) { _spriteBatch.Draw(_pixel, b.Bounds, Color.DarkRed); _spriteBatch.DrawString(_font, b.Text, new Vector2(b.Bounds.X + 10, b.Bounds.Y + 10), Color.White); } }
                else
                {
                    _spriteBatch.DrawString(_font, $"TRICKS: {_tricksWon[0]} - {_tricksWon[1]}", new Vector2(850, 20), Color.Lime);

                    if (IsGameActive() && _trump != (Suit)(-1))
                    {
                        int aceCol = 0;
                        Rectangle trumpSrc = new Rectangle(11 + (aceCol * 65), 2 + ((int)_trump * 65), 41, 59);
                        _spriteBatch.Draw(_cardSheet, new Vector2(1200, 20), trumpSrc, Color.White, 0f, Vector2.Zero, 1.5f, SpriteEffects.None, 0f);
                        _spriteBatch.DrawString(_font, "TRUMP", new Vector2(1200, 110), Color.Gold);
                    }

                    for (int i = 0; i < 4; i++)
                    {
                        int vp = (i - LocalPlayerIndex + 4) % 4;
                        string role = (i == LocalPlayerIndex) ? "(YOU)" : (vp == 2 ? "(PARTNER)" : (vp == 1 ? "(LEFT)" : "(RIGHT)"));
                        string nameDisplay = $"{PlayerNames[i]}\n{role}";
                        Color nameCol = (_turn == i) ? Color.Gold : Color.White;
                        Vector2 pos = _playerPos[vp];
                        if (_turn == i) { Rectangle border = new Rectangle((int)pos.X - 5, (int)pos.Y - 5, 150, 50); DrawDebugBox(border, Color.Gold); }
                        _spriteBatch.DrawString(_font, nameDisplay, pos, nameCol);
                        if (i == _dealer) { Rectangle dChip = new Rectangle((int)pos.X + 160, (int)pos.Y + 10, 30, 30); _spriteBatch.Draw(_pixel, dChip, Color.Cyan); _spriteBatch.DrawString(_font, "D", new Vector2(dChip.X + 8, dChip.Y + 5), Color.Black); }
                        foreach (var c in _hands[i]) _spriteBatch.Draw(_cardSheet, c.Hitbox, (i == LocalPlayerIndex || _settings.DebugMode ? c.SourceRect : Card.CardBack), Color.White);
                    }
                    foreach (var c in _table) _spriteBatch.Draw(_cardSheet, c.Hitbox, c.SourceRect, Color.White);
                    if (_upCard != null) _spriteBatch.Draw(_cardSheet, _upCard.Hitbox, _upCard.SourceRect, Color.White);
                    if (_state == GameState.Bidding1 || _state == GameState.Bidding2) foreach (var b in _uiButtons) { _spriteBatch.Draw(_pixel, b.Bounds, Color.DarkBlue); _spriteBatch.DrawString(_font, b.Text, new Vector2(b.Bounds.X + 10, b.Bounds.Y + 10), Color.White); }
                }
                if (IsGameActive()) { int chatY = 600; foreach (var line in _chatLog) { _spriteBatch.DrawString(_font, line, new Vector2(20, chatY), Color.Cyan); chatY += 20; } if (_isChatting) { _spriteBatch.Draw(_pixel, new Rectangle(10, 680, 400, 30), Color.DarkBlue); _spriteBatch.DrawString(_font, "> " + _chatInput + "_", new Vector2(20, 685), Color.White); } else { _spriteBatch.DrawString(_font, "PRESS ENTER TO CHAT", new Vector2(20, 685), Color.Gray); } }

                foreach (var bub in _chatBubbles)
                {
                    int vp = (bub.SeatIndex - LocalPlayerIndex + 4) % 4;
                    Vector2 pos = _playerPos[vp] + new Vector2(20, -40);
                    Vector2 size = _font.MeasureString(bub.Text) + new Vector2(10, 10);
                    Rectangle bRect = new Rectangle((int)pos.X, (int)pos.Y, (int)size.X, (int)size.Y);
                    _spriteBatch.Draw(_pixel, bRect, Color.White); DrawDebugBox(bRect, Color.Black);
                    _spriteBatch.DrawString(_font, bub.Text, pos + new Vector2(5, 5), Color.Black);
                }
            }
            if (_showQuitConfirm) { _spriteBatch.Draw(_pixel, new Rectangle(0, 0, 1280, 720), new Color(0, 0, 0, 150)); _spriteBatch.Draw(_pixel, new Rectangle(400, 250, 480, 200), Color.DarkRed); foreach (var b in _uiButtons) { _spriteBatch.Draw(_pixel, b.Bounds, Color.Gray); _spriteBatch.DrawString(_font, b.Text, new Vector2(b.Bounds.X + 10, b.Bounds.Y + 10), Color.White); } }
            if (_showLogoutConfirm) { _spriteBatch.Draw(_pixel, new Rectangle(0, 0, 1280, 720), new Color(0, 0, 0, 200)); _spriteBatch.Draw(_pixel, new Rectangle(400, 250, 480, 200), Color.DarkRed); _spriteBatch.DrawString(_font, $"LOG OUT OF {LoggedInName.ToUpper()}?", new Vector2(420, 270), Color.White); foreach (var b in _uiButtons) { _spriteBatch.Draw(_pixel, b.Bounds, Color.Gray); _spriteBatch.DrawString(_font, b.Text, new Vector2(b.Bounds.X + 10, b.Bounds.Y + 10), Color.White); } }
            _spriteBatch.End(); base.Draw(gameTime);
        }
    }
}