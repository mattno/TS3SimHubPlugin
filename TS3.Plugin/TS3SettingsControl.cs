using System;
using System.Windows;
using System.Windows.Controls;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    internal sealed class TS3SettingsControl : UserControl
    {
        private readonly TS3PluginSettings _settings;
        private readonly Action<TS3PluginSettings> _applySettings;
        private readonly TextBox _hostTextBox;
        private readonly TextBox _portTextBox;
        private readonly PasswordBox _apiKeyBox;
        private readonly TextBlock _messageTextBlock;

        public TS3SettingsControl(TS3PluginSettings settings, Action<TS3PluginSettings> applySettings)
        {
            _settings = settings ?? new TS3PluginSettings();
            _applySettings = applySettings ?? throw new ArgumentNullException(nameof(applySettings));

            var grid = new Grid { Margin = new Thickness(12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddLabel(grid, "Host", 0);
            _hostTextBox = AddTextBox(grid, _settings.Host, 0);

            AddLabel(grid, "Port", 1);
            _portTextBox = AddTextBox(grid, _settings.Port.ToString(), 1);

            AddLabel(grid, "API key", 2);
            _apiKeyBox = new PasswordBox { Password = _settings.ApiKey, Margin = new Thickness(4) };
            Grid.SetRow(_apiKeyBox, 2);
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
            Grid.SetRow(saveButton, 3);
            Grid.SetColumn(saveButton, 1);
            grid.Children.Add(saveButton);

            _messageTextBlock = new TextBlock { Margin = new Thickness(4), Foreground = System.Windows.Media.Brushes.Gray };
            Grid.SetRow(_messageTextBlock, 4);
            Grid.SetColumn(_messageTextBlock, 1);
            grid.Children.Add(_messageTextBlock);

            Content = grid;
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

        private void SaveButtonClick(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(_portTextBox.Text, out var port) || port < 1 || port > 65535)
            {
                _messageTextBlock.Text = "Port must be between 1 and 65535.";
                return;
            }

            if (string.IsNullOrWhiteSpace(_hostTextBox.Text))
            {
                _messageTextBlock.Text = "Host is required.";
                return;
            }

            _settings.Host = _hostTextBox.Text.Trim();
            _settings.Port = port;
            _settings.ApiKey = _apiKeyBox.Password;
            _applySettings(_settings);
            _messageTextBlock.Text = "Settings saved. Reconnecting...";
        }
    }
}
