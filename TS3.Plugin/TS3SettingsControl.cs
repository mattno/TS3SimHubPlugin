using System;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows;
using System.Windows.Controls;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    internal sealed class TS3SettingsControl : UserControl
    {
        private readonly TS3PluginSettings _settings;
        private readonly Action<TS3PluginSettings> _applySettings;
        private readonly TextBox _clientQueryEndpointTextBox;
        private readonly PasswordBox _apiKeyBox;
        private readonly TextBlock _messageTextBlock;
        private readonly TS3ClientService _service;
        private readonly Ellipse _statusIcon;
        private readonly TextBlock _statusTextBlock;
        private readonly TextBlock _serverTextBlock;
        private readonly TextBlock _channelTextBlock;

        public TS3SettingsControl(
            TS3PluginSettings settings,
            TS3ClientService service,
            Action<TS3PluginSettings> applySettings)
        {
            _settings = settings ?? new TS3PluginSettings();
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _applySettings = applySettings ?? throw new ArgumentNullException(nameof(applySettings));

            var grid = new Grid { Margin = new Thickness(12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddLabel(grid, "ClientQuery endpoint", 0);
            _clientQueryEndpointTextBox = AddTextBox(grid, _settings.ClientQueryEndpoint, 0);

            AddLabel(grid, "API key", 1);
            _apiKeyBox = new PasswordBox { Password = _settings.ApiKey, Margin = new Thickness(4) };
            Grid.SetRow(_apiKeyBox, 1);
            Grid.SetColumn(_apiKeyBox, 1);
            grid.Children.Add(_apiKeyBox);

            var saveButton = new Button
            {
                Content = "Save",
                Width = 90,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(4)
            };
            saveButton.Click += SaveButtonClick;
            Grid.SetRow(saveButton, 2);
            Grid.SetColumn(saveButton, 1);
            grid.Children.Add(saveButton);

            var instructions = new TextBlock
            {
                Text = "TeamSpeak 3 ClientQuery setup:\n" +
                       "1. Install the ClientQuery addon for the TeamSpeak 3 client.\n" +
                       "2. In TeamSpeak 3, open Tools > Options > Addons, select ClientQuery, and click Settings.\n" +
                       "3. Enable ClientQuery, configure its API key, and copy that key here.\n" +
                       "4. Use the local ClientQuery endpoint (usually 127.0.0.1:25639) and port configured by the addon " +
                       "(usually 25639). Do not use the TeamSpeak voice or ServerQuery port.\n" +
                       "5. Click Save to connect.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4),
                Foreground = System.Windows.Media.Brushes.Gray
            };
            Grid.SetRow(instructions, 3);
            Grid.SetColumn(instructions, 1);
            grid.Children.Add(instructions);

            _messageTextBlock = new TextBlock { Margin = new Thickness(4), Foreground = System.Windows.Media.Brushes.Gray };
            Grid.SetRow(_messageTextBlock, 4);
            Grid.SetColumn(_messageTextBlock, 1);
            grid.Children.Add(_messageTextBlock);

            AddLabel(grid, "Status", 5);
            var statusPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4)
            };
            _statusIcon = new Ellipse { Width = 12, Height = 12, Margin = new Thickness(0, 0, 6, 0) };
            _statusTextBlock = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            statusPanel.Children.Add(_statusIcon);
            statusPanel.Children.Add(_statusTextBlock);
            Grid.SetRow(statusPanel, 5);
            Grid.SetColumn(statusPanel, 1);
            grid.Children.Add(statusPanel);

            AddLabel(grid, "Server", 6);
            _serverTextBlock = AddValueTextBlock(grid, 6);

            AddLabel(grid, "Channel", 7);
            _channelTextBlock = AddValueTextBlock(grid, 7);

            Content = grid;

            Loaded += SettingsControlLoaded;
            Unloaded += SettingsControlUnloaded;
            UpdateStatus();
        }

        private static void AddLabel(Grid grid, string text, int row)
        {
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) };
            Grid.SetRow(label, row);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);
        }

        private static TextBox AddTextBox(Grid grid, string text, int row)
        {
            var textBox = new TextBox { Text = text ?? string.Empty, Margin = new Thickness(4) };
            Grid.SetRow(textBox, row);
            Grid.SetColumn(textBox, 1);
            grid.Children.Add(textBox);
            return textBox;
        }

        private static TextBlock AddValueTextBlock(Grid grid, int row)
        {
            var textBlock = new TextBlock
            {
                Text = string.Empty,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(textBlock, row);
            Grid.SetColumn(textBlock, 1);
            grid.Children.Add(textBlock);
            return textBlock;
        }

        private void SaveButtonClick(object sender, RoutedEventArgs e)
        {
            var settings = new TS3PluginSettings
            {
                ClientQueryEndpoint = _clientQueryEndpointTextBox.Text?.Trim(),
                ApiKey = _apiKeyBox.Password
            };

            try
            {
                settings.Validate();
            }
            catch (InvalidOperationException ex)
            {
                _messageTextBlock.Text = ex.Message;
                _messageTextBlock.Background = Brushes.Red;
                return;
            }

            _applySettings(settings);
            _messageTextBlock.Text = default;
            _messageTextBlock.Background = default;
        }

        private void SettingsControlLoaded(object sender, RoutedEventArgs e)
        {
            _service.TelemetryChanged += ServiceStateChanged;
            UpdateStatus();
        }

        private void SettingsControlUnloaded(object sender, RoutedEventArgs e)
        {
            _service.TelemetryChanged -= ServiceStateChanged;
        }

        private void ServiceStateChanged(object sender, TelemetryChangedEventArgs e)
        {
            if (!e.Changes.HasFlag(TelemetryChangeType.ServerState))
            {
                return;
            }

            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
            {
                return;
            }

            if (Dispatcher.CheckAccess())
            {
                UpdateStatus();
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(UpdateStatus));
            }
        }

        private void UpdateStatus()
        {
            _serverTextBlock.Text = string.IsNullOrEmpty(_service.Current.VirtualServer)
                ? "Not connected to a TeamSpeak server"
                : _service.Current.VirtualServer;
            _channelTextBlock.Text = string.IsNullOrEmpty(_service.Current.MyChannelName)
                ? "Not connected to a channel"
                : _service.Current.MyChannelName;

            if (_service.Current.ClientQueryConnected && _service.Current.ClientQueryAuthenticated && !string.IsNullOrEmpty(_service.Current.VirtualServer))
            {
                _statusIcon.Fill = Brushes.LimeGreen;
                _statusTextBlock.Text = "Connected and authenticated";
            }
            else if (_service.Current.ClientQueryConnected && !_service.Current.ClientQueryAuthenticated)
            {
                _statusIcon.Fill = Brushes.Goldenrod;
                _statusTextBlock.Text = "Connected to ClientQuery but not authenticated (check API key)";
            }
            else if (_service.Current.ClientQueryConnected)
            {
                _statusIcon.Fill = Brushes.Goldenrod;
                _statusTextBlock.Text = "Connected to ClientQuery";
            }
            else if (_service.Current.Retrying)
            {
                _statusIcon.Fill = Brushes.Goldenrod;
                _statusTextBlock.Text = "Waiting for TeamSpeak 3 ClientQuery";
            }
            else
            {
                _statusIcon.Fill = Brushes.IndianRed;
                _statusTextBlock.Text = "Stopped";
            }
        }
    }
}
