using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;

namespace EuchreSloshfest26
{
    public partial class Game1
    {
        // --- LOGIN SCREEN ---
        private void UpdateLoginUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton("SUBMIT", new Rectangle(540, 500, 200, 50), () =>
            {
                if (!_network.IsConnected)
                {
                    string targetHost = _settings.UseOnlineServer ? "play.euchredking.com" : "127.0.0.1";
                    _msg = $"CONNECTING TO {targetHost}...";
                    _network.Connect(targetHost);
                    return;
                }
                if (!string.IsNullOrEmpty(_regEmail) && !string.IsNullOrEmpty(_regPass))
                {
                    _settings.LastEmail = _regEmail;
                    _settings.LastPassword = _regPass;
                    SaveData();
                }
                if (_regName.Length > 0) _network.SendRegister(_regName, _regEmail, _regPass, _selectedAvatar);
                else _network.SendLogin(_regEmail, _regPass);
            }));
            _uiButtons.Add(new UIButton("BACK", new Rectangle(540, 570, 200, 50), () => _state = GameState.Welcome));
 _uiButtons.Add(new UIButton("FORGOT PASSWORD", new Rectangle(540, 630, 200, 50), () => { _state = GameState.ForgotPassword; _errorMsg = ""; _msg = ""; }));

            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released)
            {
                if (new Rectangle(440, 200, 400, 40).Contains(ms.Position)) _activeInput = 0;
                if (new Rectangle(440, 280, 400, 40).Contains(ms.Position)) _activeInput = 1;
                if (new Rectangle(440, 360, 400, 40).Contains(ms.Position)) _activeInput = 2;
                for (int i = 0; i < 12; i++) { if (new Rectangle(440 + (i % 6 * 70), 420 + (i / 6 * 40), 60, 30).Contains(ms.Position)) _selectedAvatar = i; }
                foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
            }
        }

        private void DrawLoginScreen()
        {
            _spriteBatch.DrawString(_font, "ACCOUNT LOGIN / REGISTER", new Vector2(480, 50), Color.Cyan);
            string target = _settings.UseOnlineServer ? "ONLINE (AWS)" : "LOCAL (127.0.0.1)";
            string status = _network.IsConnected ? "CONNECTED" : "NOT CONNECTED";
            Color statColor = _network.IsConnected ? Color.Lime : Color.Red;

            _spriteBatch.DrawString(_font, $"TARGET: {target}", new Vector2(480, 90), Color.Gold);
            _spriteBatch.DrawString(_font, $"STATUS: {status}", new Vector2(480, 120), statColor);

            _spriteBatch.DrawString(_font, "DISPLAY NAME (REGISTER ONLY):", new Vector2(440, 170), Color.White);
            _spriteBatch.Draw(_pixel, new Rectangle(440, 200, 400, 40), _activeInput == 0 ? Color.DarkBlue : Color.Gray);
            _spriteBatch.DrawString(_font, _regName, new Vector2(450, 205), Color.White);
            _spriteBatch.DrawString(_font, "EMAIL:", new Vector2(440, 250), Color.White);
            _spriteBatch.Draw(_pixel, new Rectangle(440, 280, 400, 40), _activeInput == 1 ? Color.DarkBlue : Color.Gray);
            _spriteBatch.DrawString(_font, _regEmail, new Vector2(450, 285), Color.White);
            _spriteBatch.DrawString(_font, "PASSWORD:", new Vector2(440, 330), Color.White);
            _spriteBatch.Draw(_pixel, new Rectangle(440, 360, 400, 40), _activeInput == 2 ? Color.DarkBlue : Color.Gray);
            _spriteBatch.DrawString(_font, new string('*', _regPass.Length), new Vector2(450, 365), Color.White);
            _spriteBatch.DrawString(_font, "AVATAR:", new Vector2(440, 405), Color.White);
            for (int i = 0; i < 12; i++) { Rectangle r = new Rectangle(440 + (i % 6 * 70), 420 + (i / 6 * 40), 60, 30); _spriteBatch.Draw(_pixel, r, _selectedAvatar == i ? Color.Gold : Color.DarkGreen); _spriteBatch.DrawString(_font, "AV" + i, new Vector2(r.X + 5, r.Y + 5), Color.White); }
            foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkGreen); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
        }

        // --- STATISTICS SCREEN ---
        private void UpdateStatisticsUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton("BACK", new Rectangle(540, 600, 200, 50), () => _state = GameState.Welcome));
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
        }

        private void DrawStatisticsScreen()
        {
            DrawMenuScreen("CAREER STATISTICS");
            _spriteBatch.DrawString(_font, $"WINS: {_stats.MultiPlayer.GamesWon}", new Vector2(400, 200), Color.Lime);
            _spriteBatch.DrawString(_font, $"LOSSES: {_stats.MultiPlayer.GamesLost}", new Vector2(400, 250), Color.Red);
            _spriteBatch.DrawString(_font, $"TRICKS: {_stats.MultiPlayer.TricksWon}", new Vector2(400, 300), Color.Gold);
        }

        // --- ADMIN SCREEN ---
        private void UpdateAdminUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton($"DEBUG MODE: {_settings.DebugMode}", new Rectangle(100, 600, 300, 50), () => { _settings.DebugMode = !_settings.DebugMode; SaveData(); }));
            _uiButtons.Add(new UIButton("BACK", new Rectangle(40, 650, 100, 40), () => _state = GameState.Welcome));
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released)
            {
                foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
                for (int i = 0; i < _network.AdminUserList.Count; i++) { if (new Rectangle(1100, 100 + (i * 30), 80, 25).Contains(ms.Position)) { string email = _network.AdminUserList[i].Split('|')[1]; _network.SendAdminDelete(email); } }
            }
        }

        private void DrawAdminScreen()
        {
            _spriteBatch.DrawString(_font, "GOD MODE / ADMIN PANEL", new Vector2(500, 50), Color.Red);
            for (int i = 0; i < _network.AdminUserList.Count; i++)
            {
                string[] data = _network.AdminUserList[i].Split('|');
                _spriteBatch.DrawString(_font, $"{data[0]} ({data[1]}) - Bails: {data[3]}", new Vector2(100, 100 + (i * 30)), Color.Yellow);
                Rectangle delBtn = new Rectangle(1100, 100 + (i * 30), 80, 25);
                _spriteBatch.Draw(_pixel, delBtn, Color.DarkRed);
                _spriteBatch.DrawString(_font, "DELETE", new Vector2(1105, 103), Color.White);
            }
            foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.Gray); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
        }

        // --- SETTINGS SCREEN ---
        private void UpdateSettingsUI(MouseState ms)
        {
            _uiButtons.Clear();
            int leftX = 250; int rightX = 700; int startY = 180; int gap = 65;
            _uiButtons.Add(new UIButton($"OPPONENT SKILL: {_settings.OpponentSkill}", new Rectangle(leftX, startY, 350, 50), () => { _settings.OpponentSkill = (AiSkill)(((int)_settings.OpponentSkill + 1) % 3); SaveData(); }));
            _uiButtons.Add(new UIButton($"STICK DEALER: {(_settings.StickTheDealer ? "ON" : "OFF")}", new Rectangle(leftX, startY + gap, 350, 50), () => { _settings.StickTheDealer = !_settings.StickTheDealer; SaveData(); }));
            _uiButtons.Add(new UIButton($"CDN LONER: {(_settings.CanadianLoner ? "ON" : "OFF")}", new Rectangle(leftX, startY + gap * 2, 350, 50), () => { _settings.CanadianLoner = !_settings.CanadianLoner; SaveData(); }));
            _uiButtons.Add(new UIButton($"AUTO-FINISH: {(_settings.AutoPlayDecisive ? "ON" : "OFF")}", new Rectangle(leftX, startY + gap * 3, 350, 50), () => { _settings.AutoPlayDecisive = !_settings.AutoPlayDecisive; SaveData(); }));
            _uiButtons.Add(new UIButton($"INPUT: {(_settings.TapStyle == TapMethod.Single ? "SINGLE TAP" : "DOUBLE TAP")}", new Rectangle(rightX, startY, 350, 50), () => { _settings.TapStyle = (TapMethod)(((int)_settings.TapStyle + 1) % 2); SaveData(); }));
            _uiButtons.Add(new UIButton($"SOUND: {(_settings.SoundEnabled ? "ON" : "OFF")}", new Rectangle(rightX, startY + gap, 350, 50), () => { _settings.SoundEnabled = !_settings.SoundEnabled; SaveData(); }));
            _uiButtons.Add(new UIButton($"SPEED: {_settings.Speed}", new Rectangle(rightX, startY + gap * 2, 350, 50), () => { _settings.Speed = (GameSpeed)(((int)_settings.Speed + 1) % 3); SaveData(); }));
            string srvName = _settings.UseOnlineServer ? "ONLINE (AWS)" : "LOCAL (127.0.0.1)";
            _uiButtons.Add(new UIButton($"SERVER: {srvName}", new Rectangle(rightX, startY + gap * 3, 350, 50), () => { _settings.UseOnlineServer = !_settings.UseOnlineServer; SaveData(); }));
            _uiButtons.Add(new UIButton("BACK TO MENU", new Rectangle(40, 650, 200, 40), () => _state = GameState.Welcome));
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
        }

        private void DrawSettingsScreen()
        {
            DrawMenuScreen("SETTINGS");
            int leftX = 250; int rightX = 700; int startY = 180;
            _spriteBatch.DrawString(_font, "GAME RULES", new Vector2(leftX, startY - 40), Color.Cyan);
            _spriteBatch.DrawString(_font, "PREFERENCES", new Vector2(rightX, startY - 40), Color.Cyan);
        }

        // --- ACHIEVEMENTS SCREEN ---
        private void UpdateAchievementsUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton("BACK", new Rectangle(540, 650, 200, 50), () => _state = GameState.Welcome));
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
        }

        private void DrawAchievementsScreen()
        {
            DrawMenuScreen("ACHIEVEMENTS");
            if (_achievementSheet != null) _spriteBatch.DrawString(_font, "Achievements coming soon...", new Vector2(400, 300), Color.White);
        }

        private void HandleLogoutUI(MouseState ms)
        {
            _uiButtons.Clear();
            _uiButtons.Add(new UIButton("YES (LOGOUT)", new Rectangle(500, 350, 100, 50), () => { _state = GameState.Welcome; _showLogoutConfirm = false; LoggedInName = ""; _network.Disconnect(); }));
            _uiButtons.Add(new UIButton("NO", new Rectangle(620, 350, 100, 50), () => _showLogoutConfirm = false));
            if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released) foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
            _lastMS = ms;
        }
    

 // --- VERIFY EMAIL / PASSWORD RESET UI (NEW) ---
 private void UpdateVerifyEmailUI(MouseState ms)
 {
  _uiButtons.Clear();
  _uiButtons.Add(new UIButton("SUBMIT CODE", new Rectangle(540, 520, 200, 50), () => { _network.SendVerifyEmail(_regEmail, _verifyCode); }));
  _uiButtons.Add(new UIButton("BACK", new Rectangle(540, 590, 200, 50), () => { _state = GameState.Login; _errorMsg = ""; }));
  if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released)
  {
   foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
  }
 }

 private void DrawVerifyEmailScreen()
 {
  _spriteBatch.DrawString(_font, "VERIFY YOUR EMAIL", new Vector2(520, 80), Color.Cyan);
  _spriteBatch.DrawString(_font, "EMAIL:", new Vector2(440, 200), Color.White);
  _spriteBatch.DrawString(_font, _regEmail, new Vector2(520, 200), Color.Gold);
  _spriteBatch.DrawString(_font, "CODE:", new Vector2(440, 280), Color.White);
  _spriteBatch.Draw(_pixel, new Rectangle(440, 320, 400, 40), Color.DarkBlue);
  _spriteBatch.DrawString(_font, _verifyCode, new Vector2(450, 325), Color.White);
  if (!string.IsNullOrEmpty(_errorMsg)) _spriteBatch.DrawString(_font, "ERROR: " + _errorMsg, new Vector2(440, 380), Color.Red);
  else if (!string.IsNullOrEmpty(_msg)) _spriteBatch.DrawString(_font, _msg, new Vector2(440, 380), Color.Yellow);
  foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkGreen); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
 }

 private void UpdateForgotPasswordUI(MouseState ms)
 {
  _uiButtons.Clear();
  _uiButtons.Add(new UIButton("SEND RESET CODE", new Rectangle(540, 520, 240, 50), () => { _network.SendRequestPasswordReset(_regEmail); }));
  _uiButtons.Add(new UIButton("BACK", new Rectangle(540, 590, 200, 50), () => { _state = GameState.Login; _errorMsg = ""; }));
  if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released)
  {
   foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
  }
 }

 private void DrawForgotPasswordScreen()
 {
  _spriteBatch.DrawString(_font, "RESET PASSWORD", new Vector2(520, 80), Color.Cyan);
  _spriteBatch.DrawString(_font, "EMAIL:", new Vector2(440, 260), Color.White);
  _spriteBatch.Draw(_pixel, new Rectangle(440, 320, 400, 40), Color.DarkBlue);
  _spriteBatch.DrawString(_font, _regEmail, new Vector2(450, 325), Color.White);
  foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkGreen); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
 }

 private void UpdateResetPasswordUI(MouseState ms)
 {
  _uiButtons.Clear();
  _uiButtons.Add(new UIButton("CONFIRM", new Rectangle(540, 560, 200, 50), () => { _network.SendResetPasswordConfirm(_regEmail, _resetCode, _resetNewPass); }));
  _uiButtons.Add(new UIButton("BACK", new Rectangle(540, 630, 200, 50), () => { _state = GameState.Login; _errorMsg = ""; }));
  if (ms.LeftButton == ButtonState.Pressed && _lastMS.LeftButton == ButtonState.Released)
  {
   foreach (var btn in _uiButtons) if (btn.Bounds.Contains(ms.Position)) btn.OnClick?.Invoke();
  }
 }

 private void DrawResetPasswordScreen()
 {
  _spriteBatch.DrawString(_font, "ENTER RESET CODE", new Vector2(500, 80), Color.Cyan);
  _spriteBatch.DrawString(_font, "CODE:", new Vector2(440, 260), Color.White);
  _spriteBatch.Draw(_pixel, new Rectangle(440, 300, 400, 40), Color.DarkBlue);
  _spriteBatch.DrawString(_font, _resetCode, new Vector2(450, 305), Color.White);
  _spriteBatch.DrawString(_font, "NEW PASS:", new Vector2(440, 350), Color.White);
  _spriteBatch.Draw(_pixel, new Rectangle(440, 380, 400, 40), Color.DarkBlue);
  _spriteBatch.DrawString(_font, new string('*', _resetNewPass.Length), new Vector2(450, 385), Color.White);
  foreach (var btn in _uiButtons) { _spriteBatch.Draw(_pixel, btn.Bounds, Color.DarkGreen); _spriteBatch.DrawString(_font, btn.Text, new Vector2(btn.Bounds.X + 10, btn.Bounds.Y + 10), Color.White); }
 }
 // --- END NEW UI ---
}
}