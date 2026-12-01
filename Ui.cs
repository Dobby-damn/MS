using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InterviewCorgi
{
    public static class Ui
    {
        public static Brush Brush(string hex)
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
            catch { return new SolidColorBrush(Color.FromRgb(23, 32, 51)); }
        }

        public static TextBlock Text(string text, double size = 14, string color = "#172033", bool bold = false)
        {
            return new TextBlock { Text = text ?? "", FontSize = size, Foreground = Brush(color),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                FontFamily = new FontFamily("Microsoft YaHei UI"), TextWrapping = TextWrapping.Wrap,
                LineHeight = size * 1.55, Margin = new Thickness(0, 0, 0, 7) };
        }

        public static Button Button(string label, Action onClick, bool primary = false)
        {
            var button = new Button { Content = label, FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 13, FontWeight = FontWeights.SemiBold, Padding = new Thickness(18, 11, 18, 11),
                Margin = new Thickness(0, 3, 8, 3), MinHeight = 38, Cursor = System.Windows.Input.Cursors.Hand,
                Background = Brush(primary ? "#245EEB" : "#F4F6FA"),
                Foreground = Brush(primary ? "#FFFFFF" : "#34415B"),
                BorderBrush = Brush(primary ? "#245EEB" : "#E2E7EF"), BorderThickness = new Thickness(1) };
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var hover = new Trigger { Property = System.Windows.Controls.Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(System.Windows.Controls.Button.BackgroundProperty, Brush(primary ? "#164ED6" : "#E9EEF8")));
            template.Triggers.Add(hover);
            var disabled = new Trigger { Property = System.Windows.Controls.Button.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(System.Windows.Controls.Button.OpacityProperty, 0.45));
            template.Triggers.Add(disabled);
            button.Template = template;
            if (onClick != null) button.Click += delegate { onClick(); };
            return button;
        }

        public static Border Card(UIElement content)
        {
            return new Border { Background = Brushes.White, BorderBrush = Brush("#E6EAF1"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
                Padding = new Thickness(24), Margin = new Thickness(0, 0, 0, 18), Child = content };
        }

        public static StackPanel Stack(params UIElement[] children)
        {
            var panel = new StackPanel();
            foreach (var child in children) if (child != null) panel.Children.Add(child);
            return panel;
        }

        public static TextBox Input(string value, Action<string> changed = null, bool multiline = false)
        {
            var input = new TextBox { Text = value ?? "", FontSize = 13,
                FontFamily = new FontFamily("Microsoft YaHei UI"), Foreground = Brush("#24324A"),
                Background = Brush("#FAFBFD"), BorderBrush = Brush("#DCE3ED"),
                BorderThickness = new Thickness(1), Padding = new Thickness(11, 9, 11, 9),
                Margin = new Thickness(0, 0, 0, 7), MinHeight = 39,
                AcceptsReturn = multiline, AcceptsTab = multiline,
                TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden };
            if (multiline) input.Height = 150;
            if (changed != null) input.TextChanged += delegate { changed(input.Text); };
            return input;
        }

        public static ComboBox Select(string[] options, string selected, Action<string> changed)
        {
            var input = new ComboBox { FontSize = 13, FontFamily = new FontFamily("Microsoft YaHei UI"),
                Padding = new Thickness(10, 8, 10, 8), MinHeight = 38,
                Margin = new Thickness(0, 0, 0, 7), Background = Brush("#FAFBFD"),
                BorderBrush = Brush("#DCE3ED"), Foreground = Brush("#24324A") };
            foreach (var option in options) input.Items.Add(option);
            if (!String.IsNullOrEmpty(selected) && !input.Items.Contains(selected)) input.Items.Add(selected);
            input.SelectedItem = selected;
            if (input.SelectedIndex < 0 && input.Items.Count > 0) input.SelectedIndex = 0;
            if (changed != null) input.SelectionChanged += delegate { changed(Convert.ToString(input.SelectedItem)); };
            return input;
        }

        public static FrameworkElement Field(string label, UIElement input)
        {
            var field = Stack(Text(label, 12, "#53617A", true), input);
            field.Margin = new Thickness(0, 0, 0, 12);
            return field;
        }

        public static FrameworkElement Row(params UIElement[] children)
        {
            var grid = new Grid();
            for (int i = 0; i < children.Length; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var wrap = new Border { Child = children[i], Margin = new Thickness(i == 0 ? 0 : 9, 0, i == children.Length - 1 ? 0 : 9, 0) };
                Grid.SetColumn(wrap, i); grid.Children.Add(wrap);
            }
            return grid;
        }

        public static void Error(string message)
        {
            MessageBox.Show(message, "面试小柯基", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
