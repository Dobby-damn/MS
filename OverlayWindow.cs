using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace InterviewCorgi
{
    public class OverlayWindow : Window
    {
        private readonly bool practice;
        private readonly Border shell;
        private readonly Border questionBox;
        private readonly TextBlock questionText;
        private readonly TextBlock statusText;
        private readonly StackPanel answerPanel;
        private readonly ScrollViewer scroll;
        private readonly Button copyButton;
        private readonly StackPanel conversationPanel;
        private readonly Dictionary<string,TurnView> turns=new Dictionary<string,TurnView>();
        private long scrollRevision;
        private bool followTail=true;
        sealed class TurnView { public Border Card,QuestionBox; public TextBlock Question,State; public StackPanel Body; public string Answer,Status; }
        private Window headerWindow;
        private bool syncingHeader;
        private bool applyingSettings;
        internal Window HeaderWindow { get { return headerWindow; } }
        private AppSettings settings;
        private string answer = "";
        private bool canCopy;
        public bool AllowClose;
        public bool CaptureProtected { get; private set; }
        public event Action HiddenByUser;
        public event Action<double, double, double, double> LayoutChanged;

        public bool CanCopy
        {
            get { return canCopy; }
            set { canCopy = value; if (copyButton != null) copyButton.IsEnabled = value; }
        }

        public OverlayWindow(string title, bool practice, AppSettings settings)
        {
            this.practice = practice;
            this.settings = settings;
            Title = title;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            MinWidth = 260; MinHeight = 180;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            Left = Math.Max(12, SystemParameters.WorkArea.Right - (practice ? settings.PracticeWidth : settings.InterviewWidth) - 28);
            Top = practice ? 85 : 50;

            shell = new Border { CornerRadius = new CornerRadius(11), BorderBrush = new SolidColorBrush(Color.FromArgb(75, 255, 255, 255)), BorderThickness = new Thickness(1) };
            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            shell.Child = layout;
            Content = shell;

            var header = new Border { Background = new SolidColorBrush(Color.FromArgb(130, 11, 18, 31)),
                CornerRadius = new CornerRadius(10, 10, 0, 0), Padding = new Thickness(11, 5, 6, 5), Cursor = Cursors.SizeAll };
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            statusText = new TextBlock { Text = title + " · 等待识别", FontSize = 11,
                Foreground = Ui.Brush("#C5D4F1"), VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            headerGrid.Children.Add(statusText);
            copyButton = HeaderButton("复制", delegate {
                if (!CanCopy || String.IsNullOrWhiteSpace(answer)) return;
                try { Clipboard.SetText(answer); copyButton.ToolTip = "已复制完整答案"; }
                catch { copyButton.ToolTip = "剪贴板暂时不可用，请重试"; }
            });
            copyButton.ToolTip = "回答完成后可复制";
            copyButton.IsEnabled = false;
            Grid.SetColumn(copyButton, 1); headerGrid.Children.Add(copyButton);
            var close = HeaderButton("×", HideByUser);
            close.FontSize = 18; close.ToolTip = "隐藏窗口，后台任务继续";
            Grid.SetColumn(close, 3); headerGrid.Children.Add(close);
            if(!practice){var latest=HeaderButton("最新",()=>{followTail=true;scrollRevision++;scroll.ScrollToEnd();});latest.ToolTip="回到最新问答并跟随新内容";Grid.SetColumn(latest,2);headerGrid.Children.Add(latest);}
            header.Child = headerGrid;
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                DependencyObject target = e.OriginalSource as DependencyObject;
                while (target != null && target != header) {
                    if (target is Button) return;
                    target = target is Visual ? VisualTreeHelper.GetParent(target) : LogicalTreeHelper.GetParent(target);
                }
                if (headerWindow != null) { try { headerWindow.DragMove(); } catch (InvalidOperationException) { } }
            };

            questionText = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 8, 10, 8) };
            questionBox = new Border { CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 0, 12), Child = questionText, Visibility = Visibility.Collapsed };
            answerPanel = new StackPanel();
            conversationPanel=new StackPanel{Visibility=Visibility.Collapsed};
            var content = new StackPanel { Margin = new Thickness(14, 12, 14, 4) };
            content.Children.Add(questionBox); content.Children.Add(answerPanel);content.Children.Add(conversationPanel);
            scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly };
            Grid.SetRow(scroll, 1); layout.Children.Add(scroll);
            SourceInitialized += delegate {
                CaptureProtected = Native.ProtectWindow(this);
                Native.SetOverlayInput(this, true);
                // The entire layered body HWND is transparent to other processes.
                // A separate owned title HWND is the sole interactive region.
                headerWindow = new Window { Title = title + " · 标题栏", Owner = this,
                    WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                    ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                    Topmost = true, Height = 36, Content = header, FontFamily = FontFamily };
                headerWindow.SourceInitialized += delegate {
                    CaptureProtected = Native.ProtectWindow(headerWindow) && CaptureProtected;
                    Native.SetOverlayInput(headerWindow, false);
                };
                headerWindow.LocationChanged += delegate {
                    if (headerWindow == null || syncingHeader || !headerWindow.IsVisible) return;
                    syncingHeader = true;
                    Left = headerWindow.Left; Top = headerWindow.Top;
                    syncingHeader = false;
                };
                headerWindow.Closed += delegate { headerWindow = null; };
                Dispatcher.BeginInvoke(new Action(SyncHeader));
            };
            IsVisibleChanged += delegate { SyncHeader(); };
            Loaded += delegate { SyncHeader(); };
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (!AllowClose) { e.Cancel = true; HideByUser(); }
            };
            LocationChanged += delegate { SyncHeader(); NotifyLayout(); };
            SizeChanged += delegate { SyncHeader(); NotifyLayout(); };
            ApplySettings(settings);
            SetContent("", "开启服务后，识别到的问题和回答会显示在这里。", "准备就绪");
        }

        private void SyncHeader()
        {
            if (headerWindow == null || syncingHeader) return;
            syncingHeader = true;
            try {
                headerWindow.Left = Left; headerWindow.Top = Top; headerWindow.Width = Width;
                if (IsVisible) { if (!headerWindow.IsVisible) headerWindow.Show(); }
                else headerWindow.Hide();
            } finally { syncingHeader = false; }
        }

        private void NotifyLayout()
        {
            if (IsLoaded && !applyingSettings && LayoutChanged != null) LayoutChanged(Left, Top, Width, Height);
        }

        private Button HeaderButton(string label, Action action)
        {
            var button = Ui.Button(label, action);
            button.Background = Brushes.Transparent; button.Foreground = Ui.Brush("#D9E4F7");
            button.BorderThickness = new Thickness(0); button.Padding = new Thickness(7, 1, 7, 1);
            button.MinHeight = 23; button.FontSize = 10; button.Margin = new Thickness(3, 0, 0, 0);
            return button;
        }

        private void HideByUser()
        {
            Hide(); if (HiddenByUser != null) HiddenByUser();
        }

        private static double Clamp(double v, double low, double high)
        { return Double.IsNaN(v) || Double.IsInfinity(v) ? low : Math.Max(low, Math.Min(high, v)); }

        private Brush WithOpacity(string color, double opacity)
        {
            var brush = Ui.Brush(color).Clone(); brush.Opacity = Clamp(opacity, 0, 1); return brush;
        }

        public void ApplySettings(AppSettings value)
        {
            settings = value;
            applyingSettings = true;
            try {
                Width = Clamp(practice ? value.PracticeWidth : value.InterviewWidth, MinWidth, 1800);
                Height = Clamp(practice ? value.PracticeHeight : value.InterviewHeight, MinHeight, 1400);
            } finally { applyingSettings = false; }
            shell.Background = WithOpacity(value.BackgroundColor, value.BackgroundOpacity);
            questionBox.Background = WithOpacity(value.QuestionBackground, value.QuestionBackgroundOpacity);
            questionText.Foreground = WithOpacity(value.QuestionColor, value.QuestionOpacity);
            questionText.FontSize = Clamp(value.QuestionFontSize, 10, 36);
            questionText.FontWeight = FontWeights.SemiBold;
            questionText.LineHeight = Clamp(value.FontSize, 10, 36) * Clamp(value.LineHeight, 1, 2.5);
            if(turns.Count==0)RenderAnswer(answer);else foreach(var view in turns.Values){StyleTurn(view);RenderAnswer(view.Answer,view.Body);}
            NotifyLayout();
        }

        void StyleTurn(TurnView view)
        {
            view.QuestionBox.Background=WithOpacity(settings.QuestionBackground,settings.QuestionBackgroundOpacity);
            view.Question.Foreground=WithOpacity(settings.QuestionColor,settings.QuestionOpacity);view.Question.FontSize=Clamp(settings.QuestionFontSize,10,36);
            view.State.Foreground=WithOpacity(settings.TextColor,settings.TextOpacity);
        }
        Action PreserveReading()
        {
            bool following=followTail&&(scroll.ScrollableHeight<1||scroll.VerticalOffset>=scroll.ScrollableHeight-35);
            double offset=scroll.VerticalOffset;long revision=++scrollRevision;
            return ()=>Dispatcher.BeginInvoke(new Action(()=>{if(revision!=scrollRevision)return;scroll.UpdateLayout();if(following)scroll.ScrollToEnd();else scroll.ScrollToVerticalOffset(offset);}),System.Windows.Threading.DispatcherPriority.Background);
        }
        public void UpdateInterviewTurn(string id,string question,string value,string status)
        {
            if(practice){SetContent(question,value,status);return;}
            var restore=PreserveReading();questionBox.Visibility=Visibility.Collapsed;answerPanel.Visibility=Visibility.Collapsed;conversationPanel.Visibility=Visibility.Visible;
            TurnView view;
            if(!turns.TryGetValue(id,out view)){
                view=new TurnView{Question=new TextBlock{TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,Margin=new Thickness(8)},Body=new StackPanel(),State=new TextBlock{FontSize=11,Margin=new Thickness(0,5,0,8)}};
                view.QuestionBox=new Border{Child=view.Question,CornerRadius=new CornerRadius(6),Margin=new Thickness(0,0,0,8)};
                var content=new StackPanel();content.Children.Add(view.QuestionBox);content.Children.Add(view.Body);content.Children.Add(view.State);
                view.Card=new Border{Child=content,Margin=new Thickness(0,0,0,14),BorderThickness=new Thickness(0,0,0,1),BorderBrush=new SolidColorBrush(Color.FromArgb(60,255,255,255))};
                turns.Add(id,view);conversationPanel.Children.Add(view.Card);
            }
            view.Question.Text=question??"";view.Answer=value??"";view.Status=status;view.State.Text=status;StyleTurn(view);RenderAnswer(view.Answer,view.Body);
            UpdateConversationCopy();SetStatus(status);restore();
        }
        public void RemoveInterviewTurn(string id)
        {
            TurnView view;if(!turns.TryGetValue(id,out view))return;var restore=PreserveReading();conversationPanel.Children.Remove(view.Card);turns.Remove(id);UpdateConversationCopy();SetStatus("已忽略简短应答，继续监听");restore();
        }
        void UpdateConversationCopy()
        {
            var latest=conversationPanel.Children.OfType<Border>().Reverse().Select(card=>turns.Values.First(v=>v.Card==card)).FirstOrDefault(v=>v.Status=="完成");
            answer=latest==null?"":latest.Answer;CanCopy=latest!=null;copyButton.ToolTip="复制最近一条完整答案";
        }

        public void SetContent(string question, string value, string status)
        {
            turns.Clear();conversationPanel.Children.Clear();conversationPanel.Visibility=Visibility.Collapsed;answerPanel.Visibility=Visibility.Visible;followTail=true;scrollRevision++;
            bool following = scroll.ScrollableHeight < 1 || scroll.VerticalOffset >= scroll.ScrollableHeight - 35;
            double previousOffset = scroll.VerticalOffset;
            questionText.Text = question ?? "";
            questionBox.Visibility = String.IsNullOrWhiteSpace(question) ? Visibility.Collapsed : Visibility.Visible;
            answer = value ?? "";
            RenderAnswer(answer);
            SetStatus(status);
            CanCopy = !String.IsNullOrWhiteSpace(answer) && (status == "已完成" || status == "完成" || status == "回答完成");
            Dispatcher.BeginInvoke(new Action(delegate {
                if (following) scroll.ScrollToEnd(); else scroll.ScrollToVerticalOffset(previousOffset);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        public void SetStatus(string status)
        {
            statusText.Text = (practice ? "笔试" : "面试") + " · " + (status ?? "");
            questionBox.Background = WithOpacity(settings.QuestionBackground,(status??"").StartsWith("正在听")?settings.ListeningOpacity:settings.QuestionBackgroundOpacity);
            statusText.ToolTip = CaptureProtected ? "已设置屏幕捕获排除；请在会议接收端验证" : "屏幕捕获排除尚未确认，请先测试共享效果";
        }

        public void Scroll(int direction)
        {
            ManualScroll(direction<0?-90:90);
        }
        public void ScrollWheel(int delta){ManualScroll(-delta*0.75);}
        void ManualScroll(double delta){scrollRevision++;double target=Math.Max(0,Math.Min(scroll.ScrollableHeight,scroll.VerticalOffset+delta));followTail=delta>=0&&target>=scroll.ScrollableHeight-2;scroll.ScrollToVerticalOffset(target);}

        private TextBlock AnswerText()
        {
            return new TextBlock { TextWrapping = TextWrapping.Wrap,
                Foreground = WithOpacity(settings.TextColor, settings.TextOpacity),
                FontSize = Clamp(settings.FontSize, 10, 36),
                LineHeight = Clamp(settings.FontSize, 10, 36) * Clamp(settings.LineHeight, 1, 2.5),
                Margin = new Thickness(0, 0, 0, 6) };
        }

        private void RenderAnswer(string text,StackPanel destination=null)
        {
            var panel=destination??answerPanel;panel.Children.Clear();
            bool code = false; string language = ""; var buffer = new StringBuilder();
            foreach (string raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                if (raw.TrimStart().StartsWith("```"))
                {
                    if (code) { AddCode(buffer.ToString(), language,panel); buffer.Length = 0; code = false; }
                    else { code = true; language = raw.Trim().Substring(3).Trim(); }
                    continue;
                }
                if (code) { buffer.AppendLine(raw); continue; }
                if (String.IsNullOrWhiteSpace(raw)) { panel.Children.Add(new Border { Height = 4 }); continue; }
                var block = AnswerText();
                string line = raw;
                var heading = Regex.Match(line, "^(#{1,6})\\s+(.*)$");
                if (heading.Success)
                {
                    line = heading.Groups[2].Value;
                    block.FontWeight = FontWeights.Bold;
                    block.FontSize += heading.Groups[1].Value.Length < 3 ? 2 : 0;
                    block.Margin = new Thickness(0, 9, 0, 6);
                }
                else if (Regex.IsMatch(line, "^\\s*[-*+]\\s+"))
                    line = Regex.Replace(line, "^\\s*[-*+]\\s+", "• ");
                AddInlines(block, line);
                panel.Children.Add(block);
            }
            if (code || buffer.Length > 0) AddCode(buffer.ToString(), language,panel);
        }

        private void AddInlines(TextBlock block, string value)
        {
            var matches = Regex.Matches(value, "(\\*\\*[^*]+\\*\\*|`[^`]+`)");
            int last = 0;
            foreach (Match match in matches)
            {
                if (match.Index > last) block.Inlines.Add(new Run(value.Substring(last, match.Index - last)));
                if (match.Value.StartsWith("**")) block.Inlines.Add(new Bold(new Run(match.Value.Substring(2, match.Value.Length - 4))));
                else block.Inlines.Add(new Run(match.Value.Substring(1, match.Value.Length - 2)) { FontFamily = new FontFamily("Consolas"), Foreground = WithOpacity("#BFDBFE", settings.TextOpacity) });
                last = match.Index + match.Length;
            }
            if (last < value.Length) block.Inlines.Add(new Run(value.Substring(last)));
        }

        private void AddCode(string value, string language,StackPanel panel)
        {
            var stack = new StackPanel();
            if (!String.IsNullOrWhiteSpace(language)) stack.Children.Add(new TextBlock { Text = language.ToUpperInvariant(),
                TextWrapping = TextWrapping.Wrap, FontSize = 10, Foreground = WithOpacity("#9CAFCF", settings.TextOpacity), Margin = new Thickness(0, 0, 0, 6) });
            var text = AnswerText();
            text.FontFamily = new FontFamily("Consolas");
            text.TextWrapping = TextWrapping.Wrap; text.Margin = new Thickness(0);
            string pattern = "(#[^\\n]*|//[^\\n]*|\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*'|\\b(?:def|class|return|if|else|elif|for|while|in|import|from|public|private|static|void|int|double|string|var|let|const|function|new|try|catch|throw|using|select|from|where|SELECT|FROM|WHERE|True|False|null|true|false|None)\\b|\\b\\d+(?:\\.\\d+)?\\b)";
            int last = 0;
            foreach (Match match in Regex.Matches(value, pattern))
            {
                if (match.Index > last) text.Inlines.Add(new Run(value.Substring(last, match.Index - last)));
                string color = "#C4B5FD";
                if (match.Value.StartsWith("#") || match.Value.StartsWith("//")) color = "#8DA3A1";
                else if (match.Value.StartsWith("\"") || match.Value.StartsWith("'")) color = "#A7E3C4";
                else if (Char.IsDigit(match.Value[0])) color = "#FDBA88";
                text.Inlines.Add(new Run(match.Value) { Foreground = WithOpacity(color, settings.TextOpacity) });
                last = match.Index + match.Length;
            }
            if (last < value.Length) text.Inlines.Add(new Run(value.Substring(last)));
            stack.Children.Add(text);
            panel.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(90, 7, 12, 22)), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12), Margin = new Thickness(0, 3, 0, 12), Child = stack });
        }
    }
}
