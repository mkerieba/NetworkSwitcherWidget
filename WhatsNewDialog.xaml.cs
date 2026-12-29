using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetworkSwitcherWidget
{
    /// <summary>Shows the list of changes for the running version.</summary>
    public partial class WhatsNewDialog : Window
    {
        public WhatsNewDialog()
        {
            InitializeComponent();
            ApplyLanguage();
        }

        private void ApplyLanguage()
        {
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Title = Loc.Get("WhatsNewTitle");
            TbHeading.Text = Loc.Format("WhatsNewHeading", UpdateService.CurrentVersion);
            TbVersion.Text = Loc.Format("AboutVersion", UpdateService.CurrentVersion);
            TbIntro.Text = Loc.Get("WhatsNewIntro");
            BtnClose.Content = Loc.Get("AboutClose");

            ItemsPanel.Children.Clear();
            var accent = (Brush)FindResource("Accent");
            var textBrush = (Brush)FindResource("TextPrimary");
            for (int i = 1; i <= 12; i++)
            {
                string key = $"WhatsNewItem{i}";
                string text = Loc.Get(key);
                if (text == key) break; // no more localized items

                var row = new Grid { Margin = new Thickness(0, i == 1 ? 0 : 9, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var bullet = new TextBlock
                {
                    Text = "◆",
                    Foreground = accent,
                    FontSize = 8,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 4, 9, 0)
                };
                Grid.SetColumn(bullet, 0);

                var body = new TextBlock
                {
                    Text = text,
                    Foreground = textBrush,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 12,
                    LineHeight = 18,
                    TextWrapping = TextWrapping.Wrap
                };
                Grid.SetColumn(body, 1);

                row.Children.Add(bullet);
                row.Children.Add(body);
                ItemsPanel.Children.Add(row);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
