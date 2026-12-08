// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ohman {
    internal sealed class OverlayDesigner : Window {
        readonly Settings settings;
        readonly Action apply;
        readonly OverlayLayouts layouts;
        readonly ComboBox profiles = new ComboBox { MinWidth = 160 };
        readonly ListBox library = new ListBox { Height = 175 };
        readonly ListBox selection = new ListBox { Height = 230, AllowDrop = true };
        readonly TextBox query = new TextBox();
        readonly StackPanel browser = new StackPanel { Visibility = Visibility.Collapsed };
        readonly CheckBox fanControls = new CheckBox { Content = "Show fan controls", Margin = new Thickness(4), Foreground = Brushes.White };
        readonly StackPanel capturePanel = new StackPanel();
        readonly TextBox captureTarget = new TextBox { MaxLength = 96 };
        readonly TextBlock captureStatus = Label("");
        readonly StackPanel previewRows = new StackPanel();
        readonly Border preview = new Border { Padding = new Thickness(16), CornerRadius = new CornerRadius(8), Background = Ui.Card };
        readonly DispatcherTimer previewTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        Point dragStart;
        OverlayItem dragItem;
        bool rebuilding;

        internal OverlayDesigner(Window owner, Settings settings, Action apply) {
            Owner = owner;
            this.settings = settings; this.apply = apply;
            layouts = OverlayLayouts.Parse(settings.OverlayProfiles);
            Title = "Overlay Settings";
            Width = 780; Height = 660; MinWidth = 650; MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Ui.Card;
            Foreground = Brushes.White;
            FontFamily = Ui.UiFont;

            var root = new DockPanel { Margin = new Thickness(20) };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
            header.Children.Add(Label("Overlay profile"));
            header.Children.Add(profiles);
            header.Children.Add(Button("New blank profile", AddProfile));
            header.Children.Add(Button("Rename", RenameProfile));
            header.Children.Add(Button("Delete profile", DeleteProfile));
            profiles.SelectionChanged += delegate {
                if (rebuilding || profiles.SelectedIndex < 0) return;
                layouts.Index = profiles.SelectedIndex;
                Commit();
                Rebuild();
            };

            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            root.Children.Add(columns);
            var editor = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            columns.Children.Add(new ScrollViewer { Content = editor, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var commands = new StackPanel { Orientation = Orientation.Horizontal };
            editor.Children.Add(commands);
            commands.Children.Add(Button("Add Metric", delegate {
                browser.Visibility = browser.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                if (browser.Visibility == Visibility.Visible) { Filter(); query.Focus(); }
            }));
            commands.Children.Add(Button("Move up", delegate { Move(-1); }));
            commands.Children.Add(Button("Move down", delegate { Move(1); }));
            editor.Children.Add(browser);
            browser.Children.Add(Label("Search metrics by name or category"));
            browser.Children.Add(query);
            browser.Children.Add(library);
            browser.Children.Add(Button("Add selected metric", AddMetric));
            query.TextChanged += delegate { Filter(); };
            query.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) AddMetric(); };
            library.MouseDoubleClick += delegate { AddMetric(); };

            editor.Children.Add(Label("Selected metrics"));
            editor.Children.Add(selection);
            selection.PreviewMouseLeftButtonDown += StartDrag;
            selection.PreviewMouseMove += DragRow;
            selection.Drop += DropRow;

            var right = new StackPanel();
            var rightScroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetColumn(rightScroll, 1); columns.Children.Add(rightScroll);
            right.Children.Add(Label("Appearance"));
            right.Children.Add(NumberSetting("Font size", 8, 24, p => p.FontSize, (p, n) => p.FontSize = n));
            right.Children.Add(NumberSetting("Opacity (%)", 10, 100, p => p.Opacity, (p, n) => p.Opacity = n));
            right.Children.Add(fanControls);
            fanControls.Checked += delegate { SetFanControls(true); };
            fanControls.Unchecked += delegate { SetFanControls(false); };
            capturePanel.Children.Add(Label("Frame capture target (.exe name)"));
            capturePanel.Children.Add(captureTarget);
            capturePanel.Children.Add(Button("Set capture target", SaveCaptureTarget));
            capturePanel.Children.Add(Button("Pick a running game", PickCaptureTarget));
            captureTarget.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) SaveCaptureTarget(); };
            capturePanel.Children.Add(captureStatus);
            capturePanel.Children.Add(NumberSetting("Rolling window (seconds)", 1, 60,
                p => p.FrameWindowSeconds, (p, n) => p.FrameWindowSeconds = n));
            right.Children.Add(capturePanel);
            right.Children.Add(Label("Live preview"));
            preview.Child = previewRows;
            right.Children.Add(preview);
            Content = root;
            previewTimer.Tick += delegate { RefreshValues(); };
            Closed += delegate { previewTimer.Stop(); previewRows.Children.Clear(); };
            Rebuild();
        }

        static TextBlock Label(string value) {
            return new TextBlock { Text = value, Margin = new Thickness(4, 6, 6, 4), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        }

        static Button Button(string value, Action click) {
            var button = new Button { Content = value, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(3, 2, 3, 2) };
            button.Click += delegate { click(); };
            return button;
        }

        FrameworkElement NumberSetting(string title, int min, int max, Func<OverlayLayout, int> get, Action<OverlayLayout, int> set) {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(Label(title));
            var entry = new TextBox { MinWidth = 48 };
            panel.Children.Add(entry);
            Action reset = delegate { entry.Text = get(layouts.Active).ToString(CultureInfo.InvariantCulture); };
            EventHandler update = delegate {
                int value;
                if (int.TryParse(entry.Text, out value) && value >= min && value <= max && get(layouts.Active) != value) {
                    set(layouts.Active, value); Commit(); BuildPreview();
                } else reset();
            };
            entry.LostKeyboardFocus += delegate { update(null, EventArgs.Empty); };
            entry.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) update(null, EventArgs.Empty); };
            profiles.SelectionChanged += delegate { reset(); };
            reset();
            return panel;
        }

        void PickCaptureTarget() {
            var names = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            NativeProc.ReadProcessNames(names);
            var sorted = new System.Collections.Generic.List<string>(names);
            sorted.Sort(StringComparer.OrdinalIgnoreCase);
            var picker = new Window { Owner = this, Title = "Running games and apps", Width = 440, Height = 450, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var panel = new DockPanel { Margin = new Thickness(14) };
            var matches = new ListBox();
            var filter = new TextBox();
            Action refresh = delegate {
                matches.Items.Clear();
                foreach (string name in sorted)
                    if (name.IndexOf(filter.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                        matches.Items.Add(name + ".exe");
                if (matches.Items.Count > 0) matches.SelectedIndex = 0;
            };
            Action choose = delegate {
                if (matches.SelectedItem == null) return;
                captureTarget.Text = (string)matches.SelectedItem;
                picker.DialogResult = true;
            };
            filter.TextChanged += delegate { refresh(); };
            matches.MouseDoubleClick += delegate { choose(); };
            DockPanel.SetDock(filter, Dock.Top); panel.Children.Add(filter);
            var select = Button("Use selected app", choose);
            select.IsDefault = true;
            DockPanel.SetDock(select, Dock.Bottom); panel.Children.Add(select);
            panel.Children.Add(matches); picker.Content = panel;
            picker.Loaded += delegate { filter.Focus(); };
            refresh();
            if (picker.ShowDialog() == true) SaveCaptureTarget();
        }

        void SaveCaptureTarget() {
            string value = captureTarget.Text.Trim();
            if (value.Length != 0 && !OverlayFrameCapture.ValidTarget(value)) {
                captureStatus.Text = "Enter a file name such as game.exe.";
                return;
            }
            layouts.Active.CaptureProcess = value;
            Commit();
            BuildPreview();
        }

        void SetFanControls(bool enabled) {
            if (rebuilding) return;
            layouts.Active.FanControls = enabled;
            Commit();
            BuildPreview();
        }

        void AddProfile() {
            if (!layouts.CanAdd) return;
            string name;
            int ordinal = layouts.Profiles.Count + 1;
            do { name = "Overlay " + ordinal++; } while (layouts.Profiles.Exists(p => p.Name == name));
            layouts.Profiles.Add(new OverlayLayout { Name = name });
            layouts.Index = layouts.Profiles.Count - 1;
            Commit(); Rebuild();
        }

        void RenameProfile() {
            var editor = new Window { Owner = this, Title = "Rename overlay profile", Width = 350, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var stack = new StackPanel { Margin = new Thickness(16) };
            var name = new TextBox { Text = layouts.Active.Name, MaxLength = 48 };
            stack.Children.Add(name);
            var save = Button("Rename", delegate {
                var value = name.Text.Trim();
                if (value.Length == 0 || layouts.Profiles.Exists(p => p != layouts.Active && p.Name == value)) return;
                layouts.Active.Name = value;
                editor.DialogResult = true;
            });
            save.IsDefault = true; stack.Children.Add(save); editor.Content = stack;
            editor.Loaded += delegate { name.Focus(); name.SelectAll(); };
            if (editor.ShowDialog() == true) { Commit(); Rebuild(); }
        }

        void DeleteProfile() {
            if (layouts.Profiles.Count == 1) return;
            if (MessageBox.Show(this, "Delete “" + layouts.Active.Name + "”?", Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            layouts.Profiles.RemoveAt(layouts.Index);
            layouts.Index = Math.Min(layouts.Index, layouts.Profiles.Count - 1);
            Commit(); Rebuild();
        }

        void Commit() {
            lock (settings) {
                var latest = OverlayLayouts.Parse(settings.OverlayProfiles);
                foreach (var profile in layouts.Profiles) {
                    var saved = latest.Profiles.Find(p => p.Name == profile.Name);
                    if (saved != null) { profile.X = saved.X; profile.Y = saved.Y; }
                }
                settings.OverlayProfiles = layouts.Serialize();
                settings.Save();
            }
            apply();
        }

        void Rebuild() {
            rebuilding = true;
            profiles.Items.Clear();
            foreach (var profile in layouts.Profiles) profiles.Items.Add(profile.Name);
            profiles.SelectedIndex = layouts.Index;
            fanControls.IsChecked = layouts.Active.FanControls;
            rebuilding = false;
            RebuildRows(null);
        }

        void Filter() {
            if (browser.Visibility != Visibility.Visible) return;
            library.Items.Clear();
            string search = query.Text.Trim();
            ListBoxItem first = null, exact = null;
            string category = null;
            foreach (var metric in OverlayMetric.Library) {
                if (layouts.Active.Items.Exists(item => item.Metric == metric)) continue;
                string title = metric.Category + " / " + metric.Name;
                if (title.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (category != metric.Category) {
                    category = metric.Category;
                    library.Items.Add(new ListBoxItem { Content = category, IsEnabled = false, FontWeight = FontWeights.Bold });
                }
                var row = new ListBoxItem { Content = metric.Name, Tag = metric };
                if (first == null) first = row;
                if (metric.Name.Equals(search, StringComparison.OrdinalIgnoreCase)) exact = row;
                library.Items.Add(row);
            }
            library.SelectedItem = exact ?? first;
        }

        void AddMetric() {
            var row = library.SelectedItem as ListBoxItem;
            var metric = row == null ? null : row.Tag as OverlayMetric;
            if (metric == null) return;
            var item = new OverlayItem(metric);
            layouts.Active.Items.Add(item);
            Commit(); RebuildRows(item);
        }

        void RebuildRows(OverlayItem focus) {
            selection.Items.Clear();
            foreach (var item in layouts.Active.Items) {
                var panel = new DockPanel { LastChildFill = true };
                var remove = Button("Remove", delegate { layouts.Active.Items.Remove(item); Commit(); RebuildRows(null); });
                DockPanel.SetDock(remove, Dock.Right); panel.Children.Add(remove);
                var rate = new ComboBox { Margin = new Thickness(3), ToolTip = "Minimum time between overlay value updates" };
                ComboBoxItem activeRate = null;
                foreach (int ms in new[] { 500, 1000, 2000, 5000, 10000, 30000, 60000 }) {
                    var option = new ComboBoxItem { Content = ms + " ms", Tag = ms };
                    rate.Items.Add(option);
                    if (ms == item.Interval) activeRate = option;
                }
                if (activeRate == null) {
                    activeRate = new ComboBoxItem { Content = item.Interval + " ms", Tag = item.Interval };
                    rate.Items.Add(activeRate);
                }
                rate.SelectedItem = activeRate;
                rate.SelectionChanged += delegate {
                    var option = rate.SelectedItem as ComboBoxItem;
                    if (option != null) { item.Interval = (int)option.Tag; Commit(); }
                };
                DockPanel.SetDock(rate, Dock.Right); panel.Children.Add(rate);
                if (item.Metric.Id != "battery.source" && item.Metric.Demand != OverlayDemand.Fans) {
                    var graph = new CheckBox { Content = "Graph", IsChecked = item.Sparkline, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) };
                    graph.Checked += delegate { item.Sparkline = true; Commit(); BuildPreview(); };
                    graph.Unchecked += delegate { item.Sparkline = false; Commit(); BuildPreview(); };
                    DockPanel.SetDock(graph, Dock.Right); panel.Children.Add(graph);
                }
                var enabled = new CheckBox { Content = item.Metric.Name, IsChecked = item.Enabled, VerticalAlignment = VerticalAlignment.Center };
                enabled.Checked += delegate { item.Enabled = true; Commit(); BuildPreview(); };
                enabled.Unchecked += delegate { item.Enabled = false; Commit(); BuildPreview(); };
                panel.Children.Add(enabled);
                var row = new ListBoxItem { Content = panel, Tag = item, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                selection.Items.Add(row);
                if (item == focus) selection.SelectedItem = row;
            }
            Filter(); BuildPreview();
        }

        void Move(int step) {
            var row = selection.SelectedItem as ListBoxItem;
            if (row == null) return;
            var item = (OverlayItem)row.Tag;
            Reorder(item, layouts.Active.Items.IndexOf(item) + step);
        }

        void Reorder(OverlayItem item, int index) {
            var items = layouts.Active.Items;
            if (index < 0 || index >= items.Count || items.IndexOf(item) == index || !items.Remove(item)) return;
            items.Insert(index, item);
            Commit(); RebuildRows(item);
        }

        ListBoxItem RowAt(Point point) {
            var target = selection.InputHitTest(point) as DependencyObject;
            return target == null ? null : ItemsControl.ContainerFromElement(selection, target) as ListBoxItem;
        }

        void StartDrag(object sender, MouseButtonEventArgs e) {
            dragStart = e.GetPosition(selection);
            var row = RowAt(dragStart);
            dragItem = row == null ? null : row.Tag as OverlayItem;
        }

        void DragRow(object sender, MouseEventArgs e) {
            if (dragItem == null || e.LeftButton != MouseButtonState.Pressed) return;
            var offset = e.GetPosition(selection) - dragStart;
            if (Math.Abs(offset.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var item = dragItem;
            dragItem = null;
            DragDrop.DoDragDrop(selection, new DataObject(typeof(OverlayItem), item), DragDropEffects.Move);
        }

        void DropRow(object sender, DragEventArgs e) {
            var item = e.Data.GetData(typeof(OverlayItem)) as OverlayItem;
            var row = RowAt(e.GetPosition(selection));
            if (item != null && row != null) Reorder(item, layouts.Active.Items.IndexOf((OverlayItem)row.Tag));
        }

        void BuildPreview() {
            previewTimer.Stop();
            bool hasFrames = layouts.Active.Items.Exists(item => item.Metric.Demand == OverlayDemand.Frames);
            capturePanel.Visibility = hasFrames ? Visibility.Visible : Visibility.Collapsed;
            if (hasFrames) {
                captureTarget.Text = layouts.Active.CaptureProcess;
                captureStatus.Text = !OverlayFrameCapture.ValidTarget(layouts.Active.CaptureProcess)
                    ? "Choose a running game or enter its executable name."
                    : OverlayFrameCapture.CollectorAvailable
                        ? "Frame capture runs when this overlay and a frame metric are enabled."
                        : "The Windows installer includes the frame collector. Install OMI to enable capture.";
            }
            previewRows.Children.Clear();
            preview.Opacity = layouts.Active.Opacity / 100.0;
            foreach (var item in layouts.Active.Items) {
                if (!item.Enabled) continue;
                var row = Label("");
                row.Tag = item.Metric;
                row.FontSize = layouts.Active.FontSize * 96.0 / 72.0;
                previewRows.Children.Add(row);
                if (item.Sparkline && item.Metric.Id != "battery.source" && item.Metric.Demand != OverlayDemand.Fans) {
                    var graph = new Canvas { Height = 24, Width = 180, HorizontalAlignment = HorizontalAlignment.Left, Tag = item.Metric };
                    previewRows.Children.Add(graph);
                }
            }
            if (layouts.Active.FanControls) previewRows.Children.Add(Label("Fan controls"));
            if (previewRows.Children.Count == 0) {
                previewRows.Children.Add(Label("Add a metric to preview your overlay."));
                return;
            }
            RefreshValues();
            if (settings.OverlayShow && settings.OverlayAllStats) previewTimer.Start();
        }

        void RefreshValues() {
            var host = CoreHost.Instance;
            if (capturePanel.Visibility == Visibility.Visible && host != null && host.FrameCaptureStatus != null)
                captureStatus.Text = host.FrameCaptureStatus;
            foreach (FrameworkElement element in previewRows.Children) {
                var metric = element.Tag as OverlayMetric;
                if (metric == null) continue;
                var row = element as TextBlock;
                if (row != null) {
                    var text = metric.Name + "   " + (host == null ? "N/A" : host.ReadOverlayValue(metric.Id) ?? "N/A");
                    if (row.Text != text) row.Text = text;
                } else if (host != null) {
                    var plot = (Canvas)element;
                    var data = host.ReadOverlayGraph(metric.Id);
                    plot.Children.Clear();
                    if (data == null || data.Length < 2) continue;
                    double step = plot.Width / (data.Length - 1);
                    for (int i = 1; i < data.Length; i++) {
                        if (double.IsNaN(data[i - 1]) || double.IsNaN(data[i])) continue;
                        plot.Children.Add(new System.Windows.Shapes.Line {
                            X1 = (i - 1) * step, X2 = i * step, Y1 = plot.Height * (1 - data[i - 1]),
                            Y2 = plot.Height * (1 - data[i]), Stroke = Brushes.CornflowerBlue, StrokeThickness = 1.5
                        });
                    }
                }
            }
        }
    }
}
