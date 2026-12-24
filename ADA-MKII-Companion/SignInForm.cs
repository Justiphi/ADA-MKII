using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Client;

namespace ADA_MKII_Companion;

/// <summary>Server address, username and password. The password is used once and not kept.</summary>
public sealed class SignInForm : Form
{
    private readonly IServerAddressProvider _server;
    private readonly Func<IAuthClient> _auth;

    private readonly TextBox _address = new() { Dock = DockStyle.Fill };
    private readonly TextBox _username = new() { Dock = DockStyle.Fill };
    private readonly TextBox _password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly Button _signIn = new() { Text = "Sign in", AutoSize = true, Anchor = AnchorStyles.Right };
    private readonly Label _message = new() { AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = Color.Firebrick };

    public SignInForm(IServerAddressProvider server, Func<IAuthClient> auth)
    {
        _server = server;
        _auth = auth;

        Text = "Sign in to ADA";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AcceptButton = _signIn;

        _address.Text = server.BaseAddress.AbsoluteUri;
        _signIn.Click += async (_, _) => await SignInAsync();

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Padding = new Padding(16) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));

        AddRow("ADA server", _address);
        AddRow("Username", _username);
        AddRow("Password", _password);
        layout.Controls.Add(_message);
        layout.SetColumnSpan(_message, 2);
        layout.Controls.Add(_signIn);
        layout.SetColumnSpan(_signIn, 2);
        Controls.Add(layout);

        void AddRow(string label, TextBox box)
        {
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            box.AccessibleName = label;
            layout.Controls.Add(box);
        }
    }

    private async Task SignInAsync()
    {
        if (!CompanionServerAddress.IsAcceptable(_address.Text, out var address))
        {
            _message.Text = "Enter the address you use on your phone, starting with https://. "
                + "If ADA runs on this PC, http://localhost:5100 also works.";
            return;
        }

        _signIn.Enabled = false;
        _message.Text = string.Empty;

        try
        {
            await _server.SetAsync(address, CancellationToken.None);

            if (await _auth().LoginAsync(_username.Text, _password.Text, CancellationToken.None) is null)
            {
                _message.Text = "That username or password is not right.";
                return;
            }

            DialogResult = DialogResult.OK;
        }
        catch (AdaUnreachableException)
        {
            _message.Text = $"No answer from {address}. Check the ADA server is running.";
        }
        catch (AdaApiException ex)
        {
            _message.Text = $"The server refused: {ex.Message}";
        }
        finally
        {
            _signIn.Enabled = true;
        }
    }
}
