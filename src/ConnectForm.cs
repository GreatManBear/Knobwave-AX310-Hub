using System.Diagnostics;
using Knobwave.Data; using Knobwave.Ui;
namespace Knobwave;

/// Where the Home Assistant key and the Discord application go in. They are stored encrypted on this PC and only sent where they belong.
sealed class ConnectForm : Form
{
    public ConnectForm(HomeAssistant home, Discord discord)
    {
        Text = "Connect Home Assistant and Discord"; Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(580, 560); StartPosition = FormStartPosition.CenterScreen;
        var p = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(20) }; Controls.Add(p);
        var status = new Label { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(3, 14, 3, 3) };
        TextBox Box(string name, string value, bool secret) { p.Controls.Add(new Label { Text = name, AutoSize = true, Margin = new Padding(3, 6, 3, 0) }); var t = new TextBox { Text = value, Width = 510, UseSystemPasswordChar = secret, AccessibleName = name }; p.Controls.Add(t); return t; }
        void Button(string s, Func<Task<string>> work)
        {
            var b = new Button { Text = s, AutoSize = true, Margin = new Padding(3, 8, 3, 3), Padding = new Padding(8, 3, 8, 3) }; p.Controls.Add(b);
            b.Click += async (_, _) => { b.Enabled = false; status.Text = "Working…"; try { status.Text = await work(); } catch (Exception e) { status.Text = "That did not work: " + e.Message; } b.Enabled = true; };
        }
        p.Controls.Add(new Label { Text = "In Home Assistant, open your profile, then Security, and create a long-lived access token.", AutoSize = true, MaximumSize = new Size(520, 0) });
        var url = Box("Address", Secrets.Get("ha.url") is { Length: > 0 } u ? u : "http://homeassistant.local:8123", false); var token = Box("Access token", Secrets.Get("ha.token"), true);
        Button("Connect", async () =>
        {
            HomeAssistant.SocketAddress(url.Text.Trim()); Secrets.Set(("ha.url", url.Text.Trim()), ("ha.token", token.Text.Trim())); home.Reconnect();
            for (int i = 0; i < 24; i++) { await Task.Delay(500); if (home.Connected) return $"Connected, {home.Entities.Count} devices found."; } throw new Exception(home.Status);
        });
        Button("Disconnect", () => { Secrets.Set(("ha.url", ""), ("ha.token", "")); home.Reconnect(); token.Text = ""; return Task.FromResult("The key is removed from this PC."); });
        p.Controls.Add(new Label { Text = "Discord, for the buttons that rejoin your last voice channel, leave it, mute or deafen. It needs an application of your own, free and once: 1. On discord.com/developers/applications, New Application, any name. 2. Under OAuth2, switch on Public Client and add the redirect http://localhost, then save. 3. Copy the Application ID here. Discord then asks you whether it may.", AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(3, 18, 3, 3) });
        var app = Box("Application ID", Secrets.Get("discord.id"), false);
        Button("Connect Discord", async () =>
        {
            string n = app.Text.Trim(); if (n.Length is < 17 or > 20 || !n.All(char.IsAsciiDigit)) throw new Exception("the Application ID is a number of 17 to 20 digits.");
            Secrets.Set(("discord.id", n), ("discord.token", ""), ("discord.refresh", ""), ("discord.until", "")); discord.Reconnect(true); status.Text = "Look at Discord: it asks whether this may connect."; await Task.Delay(1000);
            for (int i = 0; i < 360; i++) { if (discord.Connected) return "Discord is connected. Put \"Rejoin Discord call\" on a button under Settings > Buttons."; if (i > 4 && !discord.Status.StartsWith("Waiting")) break; await Task.Delay(500); } throw new Exception(discord.Status);
        });
        Button("Disconnect Discord", () => { Secrets.Set(("discord.id", ""), ("discord.token", ""), ("discord.refresh", ""), ("discord.until", ""), ("discord.last", "")); discord.Reconnect(false); app.Text = ""; return Task.FromResult("Removed from this PC."); });
        p.Controls.Add(status); Look.Paint(this);
    }
}
