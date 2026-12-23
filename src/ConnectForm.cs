using System.Diagnostics;
using AX310Hub.Data;
namespace AX310Hub;

/// Where the Home Assistant key goes in. It is stored encrypted on this PC and only sent to your Home Assistant.
sealed class ConnectForm : Form
{
    public ConnectForm(HomeAssistant home)
    {
        Text = "Connect Home Assistant"; Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(580, 330); StartPosition = FormStartPosition.CenterScreen;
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
        p.Controls.Add(status);
    }
}
