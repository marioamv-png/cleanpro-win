using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace LimpiadorTemp
{
    public class MainWindow : Window
    {
        // Shared state
        private readonly StringBuilder _logBuilder;
        private CancellationTokenSource _cts;
        private bool _isBusy;
        private long _sessionFreedBytes;

        // Tab navigation
        private Button _tabBtnCleaner;
        private Button _tabBtnDuplicates;
        private Grid _panelCleaner;
        private Grid _panelDuplicates;
        private TextBlock _lblAdminBadge;
        private Button _btnElevate;
        private TextBox _txtLog;

        // Cleaner tab state & controls
        private readonly ObservableCollection<CleanupCategory> _categories;
        private TextBlock _lblRecoverableSize;
        private TextBlock _lblRecoverableCount;
        private TextBlock _lblSessionFreed;
        private ComboBox _cmbAgeFilter;
        private Button _btnScan;
        private Button _btnClean;
        private Button _btnCancel;
        private ProgressBar _progressBar;
        private TextBlock _lblStatus;
        private ItemsControl _categoriesList;

        // Duplicates tab state & controls
        private readonly ObservableCollection<DuplicateGroup> _duplicateGroups;
        private TextBox _txtDupFolder;
        private Button _btnBrowseFolder;
        private ComboBox _cmbMinSize;
        private CheckBox _chkSubfolders;
        private CheckBox _chkSendToRecycle;
        private TextBlock _lblDupGroupsCount;
        private TextBlock _lblDupWastedSize;
        private TextBlock _lblDupSelectedInfo;
        private StackPanel _dupResultsHost;
        private TextBlock _lblDupEmptyState;
        private ProgressBar _dupProgressBar;
        private TextBlock _lblDupStatus;
        private Button _btnDupCancel;
        private Button _btnDupSearch;
        private Button _btnDupDelete;

        // Palette (Modern Windows Dark Slate)
        private static readonly SolidColorBrush BgWindow = CreateBrush("#0F172A");
        private static readonly SolidColorBrush BgCard = CreateBrush("#1E293B");
        private static readonly SolidColorBrush BgInput = CreateBrush("#0B1220");
        private static readonly SolidColorBrush BgGroupHeader = CreateBrush("#172554");
        private static readonly SolidColorBrush BorderSubtle = CreateBrush("#334155");
        private static readonly SolidColorBrush TextPrimary = CreateBrush("#F8FAFC");
        private static readonly SolidColorBrush TextSecondary = CreateBrush("#94A3B8");
        private static readonly SolidColorBrush TextMuted = CreateBrush("#64748B");
        private static readonly SolidColorBrush AccentBlue = CreateBrush("#38BDF8");
        private static readonly SolidColorBrush AccentPrimary = CreateBrush("#0284C7");
        private static readonly SolidColorBrush AccentDanger = CreateBrush("#DC2626");
        private static readonly SolidColorBrush AccentSuccess = CreateBrush("#22C55E");
        private static readonly SolidColorBrush AccentWarning = CreateBrush("#F59E0B");
        private static readonly SolidColorBrush BadgeAdminBg = CreateBrush("#422006");
        private static readonly SolidColorBrush BadgeOkBg = CreateBrush("#052E16");

        private static SolidColorBrush CreateBrush(string hex)
        {
            SolidColorBrush brush = (SolidColorBrush)(new BrushConverter().ConvertFrom(hex));
            brush.Freeze();
            return brush;
        }

        public MainWindow()
        {
            _categories = new ObservableCollection<CleanupCategory>();
            _duplicateGroups = new ObservableCollection<DuplicateGroup>();
            _logBuilder = new StringBuilder();

            Title = "Limpiador de Windows — Temporales y Duplicados";
            Width = 1020;
            Height = 800;
            MinWidth = 880;
            MinHeight = 680;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BgWindow;
            Foreground = TextPrimary;
            FontFamily = new FontFamily("Segoe UI");

            foreach (CleanupCategory cat in CleanerEngine.CreateDefaultCategories())
            {
                cat.PropertyChanged += Category_PropertyChanged;
                _categories.Add(cat);
            }

            Content = BuildLayout();
            UpdateAdminBanner();
            SwitchTab(0);
            UpdateSummaryCards();
            UpdateDuplicateSummaryCards();

            AppendLog("Aplicación iniciada. Puedes limpiar archivos temporales o buscar archivos duplicados en la segunda pestaña.");

            Loaded += delegate
            {
                StartScanAsync();
            };

            Closing += MainWindow_Closing;
        }

        private void MainWindow_Closing(object sender, CancelEventArgs e)
        {
            if (_isBusy && _cts != null)
            {
                _cts.Cancel();
            }
        }

        private void Category_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "IsSelected" || e.PropertyName == "SizeBytes" || e.PropertyName == "FileCount")
            {
                Dispatcher.BeginInvoke(new Action(UpdateSummaryCards));
            }
        }

        private void DuplicateItem_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "IsSelectedForDelete")
            {
                Dispatcher.BeginInvoke(new Action(UpdateDuplicateSummaryCards));
            }
        }

        private UIElement BuildLayout()
        {
            Grid root = new Grid();
            root.Margin = new Thickness(20);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Header
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: Tabs
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 2: Active View
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(135) }); // 3: Shared Log

            UIElement header = BuildHeader();
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            UIElement tabBar = BuildTabBar();
            Grid.SetRow(tabBar, 1);
            root.Children.Add(tabBar);

            Grid contentHost = new Grid();
            _panelCleaner = BuildCleanerView();
            _panelDuplicates = BuildDuplicatesView();
            contentHost.Children.Add(_panelCleaner);
            contentHost.Children.Add(_panelDuplicates);
            Grid.SetRow(contentHost, 2);
            root.Children.Add(contentHost);

            UIElement logPanel = BuildLogPanel();
            Grid.SetRow(logPanel, 3);
            root.Children.Add(logPanel);

            return root;
        }

        private UIElement BuildHeader()
        {
            Grid header = new Grid();
            header.Margin = new Thickness(0, 0, 0, 12);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border iconBox = new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(10),
                Background = AccentPrimary,
                Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Viewbox vb = new Viewbox { Width = 22, Height = 22 };
            Canvas iconCanvas = new Canvas { Width = 24, Height = 24 };
            System.Windows.Shapes.Path broomPath = new System.Windows.Shapes.Path
            {
                Fill = Brushes.White,
                Data = Geometry.Parse("M19.36,2.72L20.78,4.14L15.06,9.85C16.13,11.39 16.28,13.24 15.38,14.44L9.06,8.12C10.26,7.22 12.11,7.37 13.65,8.44L19.36,2.72M5.93,17.57C3.92,15.56 2.69,13.16 2.35,10.92L7.23,8.83L14.67,16.27L12.58,21.15C10.34,20.81 7.94,19.58 5.93,17.57Z")
            };
            iconCanvas.Children.Add(broomPath);
            vb.Child = iconCanvas;
            iconBox.Child = vb;
            Grid.SetColumn(iconBox, 0);
            header.Children.Add(iconBox);

            StackPanel titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = "Limpiador de Windows",
                FontSize = 20,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimary
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = "Limpieza segura de archivos temporales y detección de archivos duplicados por SHA-256.",
                FontSize = 12,
                Foreground = TextSecondary,
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(titleStack, 1);
            header.Children.Add(titleStack);

            StackPanel rightPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            Border badgeBorder = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 8, 0),
                BorderThickness = new Thickness(1),
                BorderBrush = BorderSubtle,
                Background = BgCard
            };
            _lblAdminBadge = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            badgeBorder.Child = _lblAdminBadge;
            rightPanel.Children.Add(badgeBorder);

            _btnElevate = CreateStyledButton("Ejecutar como Admin", BgCard, TextPrimary, BorderSubtle);
            _btnElevate.Padding = new Thickness(12, 6, 12, 6);
            _btnElevate.FontSize = 12;
            _btnElevate.Click += BtnElevate_Click;
            rightPanel.Children.Add(_btnElevate);

            Grid.SetColumn(rightPanel, 2);
            header.Children.Add(rightPanel);

            return header;
        }

        private UIElement BuildTabBar()
        {
            Border bar = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(4),
                Margin = new Thickness(0, 0, 0, 12),
                HorizontalAlignment = HorizontalAlignment.Left
            };

            StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal };

            _tabBtnCleaner = CreateStyledButton("Archivos temporales", AccentPrimary, Brushes.White, Brushes.Transparent);
            _tabBtnCleaner.Padding = new Thickness(18, 7, 18, 7);
            _tabBtnCleaner.FontSize = 13;
            _tabBtnCleaner.FontWeight = FontWeights.SemiBold;
            _tabBtnCleaner.Margin = new Thickness(0, 0, 4, 0);
            _tabBtnCleaner.Click += delegate { SwitchTab(0); };
            tabs.Children.Add(_tabBtnCleaner);

            _tabBtnDuplicates = CreateStyledButton("Buscador de duplicados", Brushes.Transparent, TextSecondary, Brushes.Transparent);
            _tabBtnDuplicates.Padding = new Thickness(18, 7, 18, 7);
            _tabBtnDuplicates.FontSize = 13;
            _tabBtnDuplicates.FontWeight = FontWeights.SemiBold;
            _tabBtnDuplicates.Click += delegate { SwitchTab(1); };
            tabs.Children.Add(_tabBtnDuplicates);

            bar.Child = tabs;
            return bar;
        }

        private void SwitchTab(int index)
        {
            bool isCleaner = (index == 0);
            _panelCleaner.Visibility = isCleaner ? Visibility.Visible : Visibility.Collapsed;
            _panelDuplicates.Visibility = isCleaner ? Visibility.Collapsed : Visibility.Visible;

            _tabBtnCleaner.Background = isCleaner ? AccentPrimary : Brushes.Transparent;
            _tabBtnCleaner.Foreground = isCleaner ? Brushes.White : TextSecondary;

            _tabBtnDuplicates.Background = !isCleaner ? AccentPrimary : Brushes.Transparent;
            _tabBtnDuplicates.Foreground = !isCleaner ? Brushes.White : TextSecondary;
        }

        // =====================================================================
        // TAB 1: TEMPORARY FILES CLEANER VIEW
        // =====================================================================

        private Grid BuildCleanerView()
        {
            Grid view = new Grid();
            view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: KPIs
            view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: Toolbar
            view.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 2: List
            view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 3: Actions

            UIElement kpis = BuildKpiCards();
            Grid.SetRow(kpis, 0);
            view.Children.Add(kpis);

            UIElement toolbar = BuildToolbar();
            Grid.SetRow(toolbar, 1);
            view.Children.Add(toolbar);

            UIElement categoryPanel = BuildCategoryList();
            Grid.SetRow(categoryPanel, 2);
            view.Children.Add(categoryPanel);

            UIElement actionPanel = BuildActionBar();
            Grid.SetRow(actionPanel, 3);
            view.Children.Add(actionPanel);

            return view;
        }

        private UIElement BuildKpiCards()
        {
            Grid grid = new Grid();
            grid.Margin = new Thickness(0, 0, 0, 12);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border card1 = CreateKpiCard("ESPACIO SELECCIONADO", "0 B", AccentBlue, out _lblRecoverableSize);
            Grid.SetColumn(card1, 0);
            grid.Children.Add(card1);

            Border card2 = CreateKpiCard("ARCHIVOS SELECCIONADOS", "0", TextPrimary, out _lblRecoverableCount);
            Grid.SetColumn(card2, 2);
            grid.Children.Add(card2);

            Border card3 = CreateKpiCard("LIBERADO EN ESTA SESIÓN", "0 B", AccentSuccess, out _lblSessionFreed);
            Grid.SetColumn(card3, 4);
            grid.Children.Add(card3);

            return grid;
        }

        private Border CreateKpiCard(string title, string initialValue, Brush valueBrush, out TextBlock valueLabel)
        {
            Border card = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10)
            };

            StackPanel sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextSecondary
            });

            valueLabel = new TextBlock
            {
                Text = initialValue,
                FontSize = 21,
                FontWeight = FontWeights.Bold,
                Foreground = valueBrush,
                Margin = new Thickness(0, 3, 0, 0)
            };
            sp.Children.Add(valueLabel);

            card.Child = sp;
            return card;
        }

        private UIElement BuildToolbar()
        {
            Grid bar = new Grid();
            bar.Margin = new Thickness(0, 0, 0, 8);
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel quickSelect = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            quickSelect.Children.Add(new TextBlock
            {
                Text = "Selección rápida:",
                Foreground = TextSecondary,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });

            Button btnRec = CreateLinkButton("Recomendados");
            btnRec.Click += delegate { SelectRecommended(); };
            quickSelect.Children.Add(btnRec);

            Button btnAll = CreateLinkButton("Todos");
            btnAll.Click += delegate { SelectAll(true); };
            quickSelect.Children.Add(btnAll);

            Button btnNone = CreateLinkButton("Ninguno");
            btnNone.Click += delegate { SelectAll(false); };
            quickSelect.Children.Add(btnNone);

            Grid.SetColumn(quickSelect, 0);
            bar.Children.Add(quickSelect);

            StackPanel filterPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            filterPanel.Children.Add(new TextBlock
            {
                Text = "Filtro de seguridad:",
                Foreground = TextSecondary,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });

            _cmbAgeFilter = new ComboBox
            {
                Width = 225,
                Height = 28,
                FontSize = 12.5,
                Foreground = CreateBrush("#0F172A"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            foreach (AgeFilterOption opt in CleanerEngine.GetAgeFilterOptions())
            {
                _cmbAgeFilter.Items.Add(opt);
            }
            _cmbAgeFilter.SelectedIndex = 0;
            _cmbAgeFilter.SelectionChanged += delegate
            {
                if (IsLoaded && !_isBusy)
                {
                    StartScanAsync();
                }
            };
            filterPanel.Children.Add(_cmbAgeFilter);

            Grid.SetColumn(filterPanel, 1);
            bar.Children.Add(filterPanel);

            return bar;
        }

        private UIElement BuildCategoryList()
        {
            Border container = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6),
                Margin = new Thickness(0, 0, 0, 10)
            };

            ScrollViewer sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            _categoriesList = new ItemsControl
            {
                ItemsSource = _categories,
                ItemTemplate = BuildCategoryItemTemplate()
            };

            sv.Content = _categoriesList;
            container.Child = sv;
            return container;
        }

        private DataTemplate BuildCategoryItemTemplate()
        {
            DataTemplate template = new DataTemplate(typeof(CleanupCategory));

            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, BgInput);
            border.SetValue(Border.BorderBrushProperty, BorderSubtle);
            border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
            border.SetValue(Border.PaddingProperty, new Thickness(12, 9, 14, 9));
            border.SetValue(Border.MarginProperty, new Thickness(2, 2, 2, 2));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));

            FrameworkElementFactory grid = new FrameworkElementFactory(typeof(Grid));
            FrameworkElementFactory col0 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col0.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            FrameworkElementFactory col1 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            FrameworkElementFactory col2 = new FrameworkElementFactory(typeof(ColumnDefinition));
            col2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);

            grid.AppendChild(col0);
            grid.AppendChild(col1);
            grid.AppendChild(col2);

            FrameworkElementFactory cb = new FrameworkElementFactory(typeof(CheckBox));
            cb.SetBinding(CheckBox.IsCheckedProperty, new Binding("IsSelected") { Mode = BindingMode.TwoWay });
            cb.SetValue(CheckBox.VerticalAlignmentProperty, VerticalAlignment.Center);
            cb.SetValue(CheckBox.MarginProperty, new Thickness(0, 0, 12, 0));
            cb.SetValue(Grid.ColumnProperty, 0);
            grid.AppendChild(cb);

            FrameworkElementFactory infoStack = new FrameworkElementFactory(typeof(StackPanel));
            infoStack.SetValue(Grid.ColumnProperty, 1);
            infoStack.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Center);

            FrameworkElementFactory titleRow = new FrameworkElementFactory(typeof(StackPanel));
            titleRow.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

            FrameworkElementFactory nameText = new FrameworkElementFactory(typeof(TextBlock));
            nameText.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            nameText.SetValue(TextBlock.FontSizeProperty, 13.5);
            nameText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            nameText.SetValue(TextBlock.ForegroundProperty, TextPrimary);
            titleRow.AppendChild(nameText);

            FrameworkElementFactory adminTag = new FrameworkElementFactory(typeof(Border));
            adminTag.SetValue(Border.BackgroundProperty, BadgeAdminBg);
            adminTag.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            adminTag.SetValue(Border.PaddingProperty, new Thickness(6, 1, 6, 1));
            adminTag.SetValue(Border.MarginProperty, new Thickness(8, 0, 0, 0));
            adminTag.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);
            adminTag.SetBinding(Border.VisibilityProperty, new Binding("RequiresAdmin") { Converter = new BooleanToVisibilityConverter() });

            FrameworkElementFactory adminTagText = new FrameworkElementFactory(typeof(TextBlock));
            adminTagText.SetValue(TextBlock.TextProperty, "Admin");
            adminTagText.SetValue(TextBlock.FontSizeProperty, 10.5);
            adminTagText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            adminTagText.SetValue(TextBlock.ForegroundProperty, AccentWarning);
            adminTag.AppendChild(adminTagText);
            titleRow.AppendChild(adminTag);

            infoStack.AppendChild(titleRow);

            FrameworkElementFactory descText = new FrameworkElementFactory(typeof(TextBlock));
            descText.SetBinding(TextBlock.TextProperty, new Binding("Description"));
            descText.SetValue(TextBlock.FontSizeProperty, 12.0);
            descText.SetValue(TextBlock.ForegroundProperty, TextSecondary);
            descText.SetValue(TextBlock.MarginProperty, new Thickness(0, 2, 0, 0));
            descText.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            infoStack.AppendChild(descText);

            FrameworkElementFactory pathText = new FrameworkElementFactory(typeof(TextBlock));
            pathText.SetBinding(TextBlock.TextProperty, new Binding("DisplayPath"));
            pathText.SetValue(TextBlock.FontSizeProperty, 11.0);
            pathText.SetValue(TextBlock.ForegroundProperty, TextMuted);
            pathText.SetValue(TextBlock.MarginProperty, new Thickness(0, 1, 0, 0));
            pathText.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            infoStack.AppendChild(pathText);

            grid.AppendChild(infoStack);

            FrameworkElementFactory statsStack = new FrameworkElementFactory(typeof(StackPanel));
            statsStack.SetValue(Grid.ColumnProperty, 2);
            statsStack.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Center);
            statsStack.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            statsStack.SetValue(StackPanel.MarginProperty, new Thickness(16, 0, 0, 0));

            FrameworkElementFactory sizeText = new FrameworkElementFactory(typeof(TextBlock));
            sizeText.SetBinding(TextBlock.TextProperty, new Binding("FormattedSize"));
            sizeText.SetValue(TextBlock.FontSizeProperty, 14.0);
            sizeText.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            sizeText.SetValue(TextBlock.ForegroundProperty, AccentBlue);
            sizeText.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            statsStack.AppendChild(sizeText);

            FrameworkElementFactory countText = new FrameworkElementFactory(typeof(TextBlock));
            countText.SetBinding(TextBlock.TextProperty, new Binding("FileCountText"));
            countText.SetValue(TextBlock.FontSizeProperty, 11.5);
            countText.SetValue(TextBlock.ForegroundProperty, TextSecondary);
            countText.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            statsStack.AppendChild(countText);

            FrameworkElementFactory statusText = new FrameworkElementFactory(typeof(TextBlock));
            statusText.SetBinding(TextBlock.TextProperty, new Binding("StatusText"));
            statusText.SetValue(TextBlock.FontSizeProperty, 11.0);
            statusText.SetValue(TextBlock.ForegroundProperty, AccentSuccess);
            statusText.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            statsStack.AppendChild(statusText);

            grid.AppendChild(statsStack);

            border.AppendChild(grid);
            template.VisualTree = border;
            return template;
        }

        private UIElement BuildActionBar()
        {
            Grid panel = new Grid();
            panel.Margin = new Thickness(0, 0, 0, 10);
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel progressStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0)
            };

            _lblStatus = new TextBlock
            {
                Text = "Listo",
                FontSize = 12,
                Foreground = TextSecondary,
                Margin = new Thickness(0, 0, 0, 4),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            progressStack.Children.Add(_lblStatus);

            _progressBar = new ProgressBar
            {
                Height = 8,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Background = BgCard,
                Foreground = AccentBlue,
                BorderThickness = new Thickness(0)
            };
            progressStack.Children.Add(_progressBar);

            Grid.SetColumn(progressStack, 0);
            panel.Children.Add(progressStack);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _btnCancel = CreateStyledButton("Cancelar", BgCard, AccentWarning, AccentWarning);
            _btnCancel.Margin = new Thickness(0, 0, 8, 0);
            _btnCancel.Visibility = Visibility.Collapsed;
            _btnCancel.Click += BtnCancel_Click;
            buttons.Children.Add(_btnCancel);

            _btnScan = CreateStyledButton("Analizar", BgCard, TextPrimary, BorderSubtle);
            _btnScan.MinWidth = 110;
            _btnScan.Margin = new Thickness(0, 0, 10, 0);
            _btnScan.Click += delegate { StartScanAsync(); };
            buttons.Children.Add(_btnScan);

            _btnClean = CreateStyledButton("Limpiar seleccionados", AccentPrimary, Brushes.White, AccentPrimary);
            _btnClean.MinWidth = 170;
            _btnClean.FontWeight = FontWeights.SemiBold;
            _btnClean.Click += BtnClean_Click;
            buttons.Children.Add(_btnClean);

            Grid.SetColumn(buttons, 1);
            panel.Children.Add(buttons);

            return panel;
        }

        // =====================================================================
        // TAB 2: DUPLICATE FILE FINDER VIEW
        // =====================================================================

        private Grid BuildDuplicatesView()
        {
            Grid view = new Grid();
            view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Folder & Filters card
            view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: KPI Cards
            view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 2: Smart selection toolbar
            view.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 3: Results list
            view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 4: Progress & Actions

            // 0: Folder & Filter configuration card
            Border configCard = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 10)
            };

            StackPanel cfgStack = new StackPanel();

            // Row A: Folder textbox + Browse button
            Grid folderRow = new Grid();
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock lblDir = new TextBlock
            {
                Text = "Carpeta a analizar:",
                Foreground = TextSecondary,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(lblDir, 0);
            folderRow.Children.Add(lblDir);

            _txtDupFolder = new TextBox
            {
                Text = DuplicateFinderEngine.GetDefaultScanFolder(),
                Background = BgInput,
                Foreground = TextPrimary,
                CaretBrush = TextPrimary,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 5, 8, 5),
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_txtDupFolder, 1);
            folderRow.Children.Add(_txtDupFolder);

            _btnBrowseFolder = CreateStyledButton("Elegir carpeta...", BgWindow, TextPrimary, BorderSubtle);
            _btnBrowseFolder.Padding = new Thickness(12, 6, 12, 6);
            _btnBrowseFolder.Margin = new Thickness(8, 0, 0, 0);
            _btnBrowseFolder.FontSize = 12;
            _btnBrowseFolder.Click += BtnBrowseFolder_Click;
            Grid.SetColumn(_btnBrowseFolder, 2);
            folderRow.Children.Add(_btnBrowseFolder);

            cfgStack.Children.Add(folderRow);

            // Row B: Quick folder shortcuts + Min size + Subfolders
            Grid optsRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            optsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            optsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel presets = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            presets.Children.Add(new TextBlock
            {
                Text = "Accesos rápidos:",
                Foreground = TextSecondary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });

            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            AddFolderPresetButton(presets, "Descargas", System.IO.Path.Combine(profile, "Downloads"));
            AddFolderPresetButton(presets, "Documentos", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AddFolderPresetButton(presets, "Imágenes", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            AddFolderPresetButton(presets, "Escritorio", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddFolderPresetButton(presets, "Mi usuario", profile);

            Grid.SetColumn(presets, 0);
            optsRow.Children.Add(presets);

            StackPanel rightOpts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _chkSubfolders = new CheckBox
            {
                Content = "Incluir subcarpetas",
                IsChecked = true,
                Foreground = TextSecondary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            rightOpts.Children.Add(_chkSubfolders);

            rightOpts.Children.Add(new TextBlock
            {
                Text = "Tamaño mín.:",
                Foreground = TextSecondary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });

            _cmbMinSize = new ComboBox
            {
                Width = 195,
                Height = 26,
                FontSize = 12,
                Foreground = CreateBrush("#0F172A"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            foreach (MinSizeOption opt in DuplicateFinderEngine.GetMinSizeOptions())
            {
                _cmbMinSize.Items.Add(opt);
            }
            _cmbMinSize.SelectedIndex = 1; // >= 1 KB default
            rightOpts.Children.Add(_cmbMinSize);

            Grid.SetColumn(rightOpts, 1);
            optsRow.Children.Add(rightOpts);

            cfgStack.Children.Add(optsRow);
            configCard.Child = cfgStack;
            Grid.SetRow(configCard, 0);
            view.Children.Add(configCard);

            // 1: Duplicate KPI cards
            Grid kpiGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border dk1 = CreateKpiCard("GRUPOS DUPLICADOS", "0", AccentBlue, out _lblDupGroupsCount);
            Grid.SetColumn(dk1, 0);
            kpiGrid.Children.Add(dk1);

            Border dk2 = CreateKpiCard("ESPACIO DUPLICADO TOTAL", "0 B", AccentWarning, out _lblDupWastedSize);
            Grid.SetColumn(dk2, 2);
            kpiGrid.Children.Add(dk2);

            Border dk3 = CreateKpiCard("MARCADOS PARA ELIMINAR", "0 (0 B)", AccentSuccess, out _lblDupSelectedInfo);
            Grid.SetColumn(dk3, 4);
            kpiGrid.Children.Add(dk3);

            Grid.SetRow(kpiGrid, 1);
            view.Children.Add(kpiGrid);

            // 2: Smart selection toolbar
            Grid smartBar = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            smartBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            smartBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel smartLinks = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            smartLinks.Children.Add(new TextBlock
            {
                Text = "Selección inteligente:",
                Foreground = TextSecondary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });

            Button btnKeepOld = CreateLinkButton("Conservar más antiguo");
            btnKeepOld.Click += delegate { ApplyDupStrategy(KeepStrategy.Oldest); };
            smartLinks.Children.Add(btnKeepOld);

            Button btnKeepNew = CreateLinkButton("Conservar más reciente");
            btnKeepNew.Click += delegate { ApplyDupStrategy(KeepStrategy.Newest); };
            smartLinks.Children.Add(btnKeepNew);

            Button btnKeepShort = CreateLinkButton("Ruta más corta");
            btnKeepShort.Click += delegate { ApplyDupStrategy(KeepStrategy.ShortestPath); };
            smartLinks.Children.Add(btnKeepShort);

            Button btnClearDup = CreateLinkButton("Desmarcar todos");
            btnClearDup.Click += delegate
            {
                DuplicateFinderEngine.ClearSelections(_duplicateGroups);
                UpdateDuplicateSummaryCards();
            };
            smartLinks.Children.Add(btnClearDup);

            Grid.SetColumn(smartLinks, 0);
            smartBar.Children.Add(smartLinks);

            _chkSendToRecycle = new CheckBox
            {
                Content = "Enviar eliminados a la Papelera (seguro)",
                IsChecked = true,
                Foreground = AccentSuccess,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_chkSendToRecycle, 1);
            smartBar.Children.Add(_chkSendToRecycle);

            Grid.SetRow(smartBar, 2);
            view.Children.Add(smartBar);

            // 3: Scrollable grouped duplicate results
            Border resultsContainer = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 10)
            };

            Grid resultsInner = new Grid();

            ScrollViewer dupScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _dupResultsHost = new StackPanel();
            dupScroll.Content = _dupResultsHost;
            resultsInner.Children.Add(dupScroll);

            _lblDupEmptyState = new TextBlock
            {
                Text = "Elige una carpeta y pulsa \"Buscar duplicados\" para detectar copias idénticas byte a byte (SHA-256).",
                Foreground = TextSecondary,
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(30)
            };
            resultsInner.Children.Add(_lblDupEmptyState);

            resultsContainer.Child = resultsInner;
            Grid.SetRow(resultsContainer, 3);
            view.Children.Add(resultsContainer);

            // 4: Progress & Actions bar
            Grid dupActionBar = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            dupActionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dupActionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel dupProgStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0)
            };

            _lblDupStatus = new TextBlock
            {
                Text = "Listo para buscar duplicados.",
                FontSize = 12,
                Foreground = TextSecondary,
                Margin = new Thickness(0, 0, 0, 4),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            dupProgStack.Children.Add(_lblDupStatus);

            _dupProgressBar = new ProgressBar
            {
                Height = 8,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Background = BgCard,
                Foreground = AccentBlue,
                BorderThickness = new Thickness(0)
            };
            dupProgStack.Children.Add(_dupProgressBar);

            Grid.SetColumn(dupProgStack, 0);
            dupActionBar.Children.Add(dupProgStack);

            StackPanel dupButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _btnDupCancel = CreateStyledButton("Cancelar", BgCard, AccentWarning, AccentWarning);
            _btnDupCancel.Margin = new Thickness(0, 0, 8, 0);
            _btnDupCancel.Visibility = Visibility.Collapsed;
            _btnDupCancel.Click += BtnCancel_Click;
            dupButtons.Children.Add(_btnDupCancel);

            _btnDupSearch = CreateStyledButton("Buscar duplicados", BgCard, TextPrimary, BorderSubtle);
            _btnDupSearch.MinWidth = 145;
            _btnDupSearch.Margin = new Thickness(0, 0, 10, 0);
            _btnDupSearch.Click += BtnDupSearch_Click;
            dupButtons.Children.Add(_btnDupSearch);

            _btnDupDelete = CreateStyledButton("Eliminar duplicados", AccentDanger, Brushes.White, AccentDanger);
            _btnDupDelete.MinWidth = 165;
            _btnDupDelete.FontWeight = FontWeights.SemiBold;
            _btnDupDelete.IsEnabled = false;
            _btnDupDelete.Click += BtnDupDelete_Click;
            dupButtons.Children.Add(_btnDupDelete);

            Grid.SetColumn(dupButtons, 1);
            dupActionBar.Children.Add(dupButtons);

            Grid.SetRow(dupActionBar, 4);
            view.Children.Add(dupActionBar);

            return view;
        }

        private void AddFolderPresetButton(StackPanel host, string label, string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            Button btn = CreateLinkButton(label);
            btn.Click += delegate
            {
                _txtDupFolder.Text = path;
            };
            host.Children.Add(btn);
        }

        private void RenderDuplicateGroups()
        {
            _dupResultsHost.Children.Clear();

            if (_duplicateGroups.Count == 0)
            {
                _lblDupEmptyState.Visibility = Visibility.Visible;
                return;
            }

            _lblDupEmptyState.Visibility = Visibility.Collapsed;

            // Cap rendered groups at 250 to keep WPF UI buttery smooth if someone scans a huge archive
            int maxRender = Math.Min(_duplicateGroups.Count, 250);
            for (int i = 0; i < maxRender; i++)
            {
                DuplicateGroup group = _duplicateGroups[i];
                _dupResultsHost.Children.Add(BuildDuplicateGroupCard(group));
            }

            if (_duplicateGroups.Count > maxRender)
            {
                _dupResultsHost.Children.Add(new TextBlock
                {
                    Text = string.Format("Mostrando los {0} grupos más grandes de {1:N0} encontrados (la selección inteligente aplica a todos).",
                        maxRender, _duplicateGroups.Count),
                    Foreground = AccentWarning,
                    FontSize = 12,
                    Margin = new Thickness(8, 6, 8, 6),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }
        }

        private UIElement BuildDuplicateGroupCard(DuplicateGroup group)
        {
            Border card = new Border
            {
                Background = BgInput,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(2, 3, 2, 7)
            };

            StackPanel stack = new StackPanel();

            // Group header bar
            Border headerBar = new Border
            {
                Background = BgGroupHeader,
                CornerRadius = new CornerRadius(6, 6, 0, 0),
                Padding = new Thickness(10, 6, 10, 6)
            };
            headerBar.Child = new TextBlock
            {
                Text = group.HeaderText,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = AccentBlue,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            stack.Children.Add(headerBar);

            // File rows inside group
            for (int i = 0; i < group.Items.Count; i++)
            {
                DuplicateFileItem item = group.Items[i];
                Border rowBorder = new Border
                {
                    BorderBrush = BorderSubtle,
                    BorderThickness = i < group.Items.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                    Padding = new Thickness(10, 7, 10, 7)
                };

                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                CheckBox cb = new CheckBox
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                cb.SetBinding(CheckBox.IsCheckedProperty, new Binding("IsSelectedForDelete")
                {
                    Source = item,
                    Mode = BindingMode.TwoWay
                });
                Grid.SetColumn(cb, 0);
                row.Children.Add(cb);

                StackPanel fileInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                StackPanel nameLine = new StackPanel { Orientation = Orientation.Horizontal };
                nameLine.Children.Add(new TextBlock
                {
                    Text = item.FileName,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TextPrimary
                });

                Border keepBadge = new Border
                {
                    Background = BadgeOkBg,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                keepBadge.SetBinding(Border.VisibilityProperty, new Binding("IsRecommendedKeep")
                {
                    Source = item,
                    Converter = new BooleanToVisibilityConverter()
                });
                keepBadge.Child = new TextBlock
                {
                    Text = "Original sugerido",
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = AccentSuccess
                };
                nameLine.Children.Add(keepBadge);
                fileInfo.Children.Add(nameLine);

                fileInfo.Children.Add(new TextBlock
                {
                    Text = item.DirectoryPath,
                    FontSize = 11,
                    Foreground = TextSecondary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 1, 0, 0)
                });
                Grid.SetColumn(fileInfo, 1);
                row.Children.Add(fileInfo);

                TextBlock dateText = new TextBlock
                {
                    Text = item.LastWriteText,
                    FontSize = 11.5,
                    Foreground = TextMuted,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 12, 0)
                };
                Grid.SetColumn(dateText, 2);
                row.Children.Add(dateText);

                string capturedPath = item.FullPath;
                Button btnOpen = CreateLinkButton("Abrir carpeta");
                btnOpen.FontSize = 11.5;
                btnOpen.VerticalAlignment = VerticalAlignment.Center;
                btnOpen.Click += delegate
                {
                    RevealInExplorer(capturedPath);
                };
                Grid.SetColumn(btnOpen, 3);
                row.Children.Add(btnOpen);

                rowBorder.Child = row;
                stack.Children.Add(rowBorder);
            }

            card.Child = stack;
            return card;
        }

        private void RevealInExplorer(string filePath)
        {
            try
            {
                if (File.Exists(filePath))
                {
                    Process.Start("explorer.exe", string.Format("/select,\"{0}\"", filePath));
                }
            }
            catch (Exception ex)
            {
                AppendLog("No se pudo abrir el Explorador: " + ex.Message);
            }
        }

        private void BtnBrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Selecciona la carpeta donde buscar archivos duplicados";
                dlg.ShowNewFolderButton = false;
                if (!string.IsNullOrEmpty(_txtDupFolder.Text) && Directory.Exists(_txtDupFolder.Text))
                {
                    dlg.SelectedPath = _txtDupFolder.Text;
                }
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _txtDupFolder.Text = dlg.SelectedPath;
                }
            }
        }

        private void ApplyDupStrategy(KeepStrategy strategy)
        {
            DuplicateFinderEngine.ApplyKeepStrategy(_duplicateGroups, strategy);
            UpdateDuplicateSummaryCards();
        }

        private void UpdateDuplicateSummaryCards()
        {
            long totalWasted = 0;
            int selectedCount = 0;
            long selectedBytes = 0;

            for (int i = 0; i < _duplicateGroups.Count; i++)
            {
                DuplicateGroup grp = _duplicateGroups[i];
                totalWasted += grp.WastedBytes;
                for (int j = 0; j < grp.Items.Count; j++)
                {
                    if (grp.Items[j].IsSelectedForDelete)
                    {
                        selectedCount++;
                        selectedBytes += grp.Items[j].SizeBytes;
                    }
                }
            }

            _lblDupGroupsCount.Text = string.Format("{0:N0}", _duplicateGroups.Count);
            _lblDupWastedSize.Text = CleanerEngine.FormatBytes(totalWasted);
            _lblDupSelectedInfo.Text = string.Format("{0:N0} ({1})", selectedCount, CleanerEngine.FormatBytes(selectedBytes));
            _btnDupDelete.IsEnabled = !_isBusy && selectedCount > 0;
        }

        private async void BtnDupSearch_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;

            string folder = (_txtDupFolder.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                MessageBox.Show(this, "La carpeta especificada no existe. Elige una carpeta válida.",
                    "Carpeta no encontrada", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            MinSizeOption sizeOpt = _cmbMinSize.SelectedItem as MinSizeOption;
            DuplicateScanOptions opts = new DuplicateScanOptions
            {
                RootPath = folder,
                IncludeSubdirectories = _chkSubfolders.IsChecked == true,
                MinimumSizeBytes = sizeOpt != null ? sizeOpt.Bytes : 1024,
                SkipHiddenAndSystem = true
            };

            _duplicateGroups.Clear();
            _dupResultsHost.Children.Clear();
            _lblDupEmptyState.Text = "Buscando archivos duplicados...";
            _lblDupEmptyState.Visibility = Visibility.Visible;

            _cts = new CancellationTokenSource();
            _dupProgressBar.Value = 0;
            SetBusy(true, "Buscando duplicados...");
            _lblDupStatus.Text = "Iniciando búsqueda de duplicados...";
            AppendLog(string.Format("[Duplicados] Analizando carpeta: {0}", folder));

            IProgress<ScanProgressInfo> progress = new Progress<ScanProgressInfo>(delegate(ScanProgressInfo info)
            {
                _dupProgressBar.Value = info.Percentage;
                if (!string.IsNullOrEmpty(info.Message))
                {
                    _lblDupStatus.Text = info.Message;
                }
                if (!string.IsNullOrEmpty(info.LogLine))
                {
                    AppendLog(info.LogLine);
                }
            });

            try
            {
                DuplicateScanResult result = await DuplicateFinderEngine.FindDuplicatesAsync(opts, progress, _cts.Token);

                for (int i = 0; i < result.Groups.Count; i++)
                {
                    DuplicateGroup grp = result.Groups[i];
                    for (int j = 0; j < grp.Items.Count; j++)
                    {
                        grp.Items[j].PropertyChanged += DuplicateItem_PropertyChanged;
                    }
                    _duplicateGroups.Add(grp);
                }

                if (_duplicateGroups.Count == 0)
                {
                    _lblDupEmptyState.Text = string.Format(
                        "No se encontraron archivos duplicados en:\n{0}\n({1:N0} archivos revisados en {2:N1} s)",
                        folder, result.TotalFilesScanned, result.Elapsed.TotalSeconds);
                }

                RenderDuplicateGroups();
                _dupProgressBar.Value = 100;
                SetBusy(false, "Listo");
                _lblDupStatus.Text = string.Format(
                    "Completado: {0:N0} archivos revisados · {1:N0} grupos duplicados · {2} duplicados ({3:N1} s).",
                    result.TotalFilesScanned,
                    result.Groups.Count,
                    CleanerEngine.FormatBytes(result.TotalWastedBytes),
                    result.Elapsed.TotalSeconds);
            }
            catch (OperationCanceledException)
            {
                SetBusy(false, "Listo");
                _lblDupStatus.Text = "Búsqueda de duplicados cancelada.";
                _lblDupEmptyState.Text = "Búsqueda cancelada por el usuario.";
                AppendLog("[Duplicados] Búsqueda cancelada.");
            }
            catch (Exception ex)
            {
                SetBusy(false, "Listo");
                _lblDupStatus.Text = "Error buscando duplicados.";
                AppendLog("[Duplicados] Error: " + ex.Message);
                MessageBox.Show(this, "Error durante la búsqueda de duplicados:\n" + ex.Message,
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (_cts != null)
                {
                    _cts.Dispose();
                    _cts = null;
                }
                UpdateDuplicateSummaryCards();
            }
        }

        private async void BtnDupDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;

            List<DuplicateFileItem> toDelete = new List<DuplicateFileItem>();
            long totalBytes = 0;
            for (int i = 0; i < _duplicateGroups.Count; i++)
            {
                List<DuplicateFileItem> items = _duplicateGroups[i].Items;
                for (int j = 0; j < items.Count; j++)
                {
                    if (items[j].IsSelectedForDelete)
                    {
                        toDelete.Add(items[j]);
                        totalBytes += items[j].SizeBytes;
                    }
                }
            }

            if (toDelete.Count == 0)
            {
                return;
            }

            bool useRecycleBin = _chkSendToRecycle.IsChecked == true;
            int fullySelectedGroups = DuplicateFinderEngine.CountFullySelectedGroups(_duplicateGroups);

            StringBuilder confirm = new StringBuilder();
            confirm.AppendLine(string.Format("Se eliminarán {0:N0} archivos duplicados ({1}).",
                toDelete.Count, CleanerEngine.FormatBytes(totalBytes)));
            confirm.AppendLine(useRecycleBin
                ? "Destino: Papelera de reciclaje (podrás restaurarlos si los necesitas)."
                : "Destino: ELIMINACIÓN PERMANENTE (no se enviarán a la Papelera).");

            if (fullySelectedGroups > 0)
            {
                confirm.AppendLine();
                confirm.AppendLine(string.Format(
                    "ADVERTENCIA: En {0} grupo(s) has marcado TODAS las copias. Si continúas, no quedará ninguna copia de esos archivos.",
                    fullySelectedGroups));
            }

            confirm.AppendLine();
            confirm.Append("¿Deseas continuar?");

            MessageBoxResult res = MessageBox.Show(this, confirm.ToString(), "Confirmar eliminación de duplicados",
                MessageBoxButton.YesNo,
                fullySelectedGroups > 0 || !useRecycleBin ? MessageBoxImage.Warning : MessageBoxImage.Question,
                MessageBoxResult.No);

            if (res != MessageBoxResult.Yes)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            _dupProgressBar.Value = 0;
            SetBusy(true, "Eliminando duplicados...");
            _lblDupStatus.Text = "Eliminando archivos duplicados seleccionados...";

            IProgress<ScanProgressInfo> progress = new Progress<ScanProgressInfo>(delegate(ScanProgressInfo info)
            {
                _dupProgressBar.Value = info.Percentage;
                if (!string.IsNullOrEmpty(info.Message))
                {
                    _lblDupStatus.Text = info.Message;
                }
            });

            try
            {
                DuplicateDeleteSummary summary = await DuplicateFinderEngine.DeleteSelectedDuplicatesAsync(
                    toDelete, useRecycleBin, progress, _cts.Token);

                _sessionFreedBytes += summary.BytesFreed;
                UpdateSummaryCards();

                // Prune deleted files from UI groups
                for (int i = _duplicateGroups.Count - 1; i >= 0; i--)
                {
                    DuplicateGroup grp = _duplicateGroups[i];
                    for (int j = grp.Items.Count - 1; j >= 0; j--)
                    {
                        if (!File.Exists(grp.Items[j].FullPath))
                        {
                            grp.Items.RemoveAt(j);
                        }
                    }
                    if (grp.Items.Count < 2)
                    {
                        _duplicateGroups.RemoveAt(i);
                    }
                }

                // Renumber remaining groups
                for (int i = 0; i < _duplicateGroups.Count; i++)
                {
                    _duplicateGroups[i].GroupNumber = i + 1;
                }

                if (_duplicateGroups.Count == 0)
                {
                    _lblDupEmptyState.Text = "Todos los duplicados seleccionados fueron limpiados.";
                }
                RenderDuplicateGroups();

                string msg = string.Format(
                    "Eliminación finalizada: {0:N0} archivos {1} ({2} liberados){3}.",
                    summary.FilesDeleted,
                    useRecycleBin ? "enviados a la Papelera" : "eliminados permanentemente",
                    CleanerEngine.FormatBytes(summary.BytesFreed),
                    summary.FilesFailed > 0 ? string.Format(", {0} con error", summary.FilesFailed) : string.Empty);

                SetBusy(false, "Listo");
                _lblDupStatus.Text = msg;
                AppendLog("[Duplicados] " + msg);
                MessageBox.Show(this, msg, "Duplicados eliminados", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                SetBusy(false, "Listo");
                _lblDupStatus.Text = "Eliminación cancelada.";
                AppendLog("[Duplicados] Eliminación cancelada por el usuario.");
            }
            catch (Exception ex)
            {
                SetBusy(false, "Listo");
                _lblDupStatus.Text = "Error eliminando duplicados.";
                AppendLog("[Duplicados] Error eliminando: " + ex.Message);
                MessageBox.Show(this, "Ocurrió un error al eliminar duplicados:\n" + ex.Message,
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (_cts != null)
                {
                    _cts.Dispose();
                    _cts = null;
                }
                UpdateDuplicateSummaryCards();
            }
        }

        // =====================================================================
        // SHARED LOG PANEL & COMMON HELPERS
        // =====================================================================

        private UIElement BuildLogPanel()
        {
            Border card = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 8, 12, 10)
            };

            Grid grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid logHeader = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            logHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            logHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            logHeader.Children.Add(new TextBlock
            {
                Text = "Registro de actividad",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            });

            StackPanel logActions = new StackPanel { Orientation = Orientation.Horizontal };
            Button btnExport = CreateLinkButton("Exportar reporte");
            btnExport.Click += BtnExport_Click;
            logActions.Children.Add(btnExport);

            Button btnClearLog = CreateLinkButton("Borrar registro");
            btnClearLog.Click += delegate
            {
                _logBuilder.Clear();
                _txtLog.Text = string.Empty;
            };
            logActions.Children.Add(btnClearLog);

            Grid.SetColumn(logActions, 1);
            logHeader.Children.Add(logActions);
            Grid.SetRow(logHeader, 0);
            grid.Children.Add(logHeader);

            _txtLog = new TextBox
            {
                IsReadOnly = true,
                Background = BgInput,
                Foreground = CreateBrush("#CBD5E1"),
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.NoWrap,
                Padding = new Thickness(8, 5, 8, 5)
            };
            Grid.SetRow(_txtLog, 1);
            grid.Children.Add(_txtLog);

            card.Child = grid;
            return card;
        }

        private Button CreateStyledButton(string text, Brush background, Brush foreground, Brush border)
        {
            Button btn = new Button
            {
                Content = text,
                Background = background,
                Foreground = foreground,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(15, 8, 15, 8),
                FontSize = 13,
                Cursor = Cursors.Hand
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            bd.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
            bd.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
            bd.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
            bd.SetBinding(Border.PaddingProperty, new Binding("Padding") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            Trigger hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            tpl.Triggers.Add(hoverTrigger);

            Trigger disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            tpl.Triggers.Add(disabledTrigger);

            tpl.VisualTree = bd;
            btn.Template = tpl;
            return btn;
        }

        private Button CreateLinkButton(string text)
        {
            Button btn = new Button
            {
                Content = text,
                Background = Brushes.Transparent,
                Foreground = AccentBlue,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(2, 0, 2, 0),
                FontSize = 12,
                Cursor = Cursors.Hand
            };
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            tpl.VisualTree = cp;
            btn.Template = tpl;
            return btn;
        }

        private void UpdateAdminBanner()
        {
            bool isAdmin = CleanerEngine.IsAdministrator();
            if (isAdmin)
            {
                _lblAdminBadge.Text = "Modo Administrador activo";
                _lblAdminBadge.Foreground = AccentSuccess;
                ((Border)_lblAdminBadge.Parent).Background = BadgeOkBg;
                _btnElevate.Visibility = Visibility.Collapsed;
            }
            else
            {
                _lblAdminBadge.Text = "Modo Usuario estándar";
                _lblAdminBadge.Foreground = AccentWarning;
                ((Border)_lblAdminBadge.Parent).Background = BadgeAdminBg;
                _btnElevate.Visibility = Visibility.Visible;
            }
        }

        private void UpdateSummaryCards()
        {
            long selectedBytes = 0;
            int selectedFiles = 0;
            int selectedCategories = 0;

            for (int i = 0; i < _categories.Count; i++)
            {
                if (_categories[i].IsSelected)
                {
                    selectedBytes += _categories[i].SizeBytes;
                    selectedFiles += _categories[i].FileCount;
                    selectedCategories++;
                }
            }

            _lblRecoverableSize.Text = CleanerEngine.FormatBytes(selectedBytes);
            _lblRecoverableCount.Text = string.Format("{0:N0}", selectedFiles);
            _lblSessionFreed.Text = CleanerEngine.FormatBytes(_sessionFreedBytes);
            _btnClean.IsEnabled = !_isBusy && selectedCategories > 0;
        }

        private TimeSpan GetSelectedMinimumAge()
        {
            AgeFilterOption opt = _cmbAgeFilter.SelectedItem as AgeFilterOption;
            return opt != null ? opt.MinimumAge : TimeSpan.Zero;
        }

        private void SelectRecommended()
        {
            for (int i = 0; i < _categories.Count; i++)
            {
                _categories[i].IsSelected = _categories[i].DefaultSelected;
            }
            UpdateSummaryCards();
        }

        private void SelectAll(bool value)
        {
            for (int i = 0; i < _categories.Count; i++)
            {
                _categories[i].IsSelected = value;
            }
            UpdateSummaryCards();
        }

        private void SetBusy(bool busy, string statusMessage)
        {
            _isBusy = busy;
            _btnScan.IsEnabled = !busy;
            _cmbAgeFilter.IsEnabled = !busy;
            _btnElevate.IsEnabled = !busy;
            _btnCancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            _lblStatus.Text = statusMessage;

            _btnDupSearch.IsEnabled = !busy;
            _btnBrowseFolder.IsEnabled = !busy;
            _txtDupFolder.IsEnabled = !busy;
            _cmbMinSize.IsEnabled = !busy;
            _chkSubfolders.IsEnabled = !busy;
            _btnDupCancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

            UpdateSummaryCards();
            UpdateDuplicateSummaryCards();
        }

        private void AppendLog(string message)
        {
            string line = string.Format("[{0}] {1}", DateTime.Now.ToString("HH:mm:ss"), message);
            _logBuilder.AppendLine(line);
            _txtLog.Text = _logBuilder.ToString();
            _txtLog.ScrollToEnd();
        }

        private async void StartScanAsync()
        {
            if (_isBusy) return;

            _cts = new CancellationTokenSource();
            _progressBar.Value = 0;
            SetBusy(true, "Iniciando análisis...");
            AppendLog("Iniciando análisis de carpetas temporales...");

            IProgress<ScanProgressInfo> progress = new Progress<ScanProgressInfo>(delegate(ScanProgressInfo info)
            {
                _progressBar.Value = info.Percentage;
                if (!string.IsNullOrEmpty(info.Message))
                {
                    _lblStatus.Text = info.Message;
                }
                if (!string.IsNullOrEmpty(info.LogLine))
                {
                    AppendLog(info.LogLine);
                }
            });

            try
            {
                await CleanerEngine.ScanCategoriesAsync(_categories, GetSelectedMinimumAge(), progress, _cts.Token);
                _progressBar.Value = 100;
                SetBusy(false, "Análisis completado.");
                AppendLog("Análisis de temporales finalizado.");
            }
            catch (OperationCanceledException)
            {
                SetBusy(false, "Análisis cancelado por el usuario.");
                AppendLog("Análisis cancelado.");
            }
            catch (Exception ex)
            {
                SetBusy(false, "Error durante el análisis.");
                AppendLog("Error en análisis: " + ex.Message);
            }
            finally
            {
                if (_cts != null)
                {
                    _cts.Dispose();
                    _cts = null;
                }
                UpdateSummaryCards();
            }
        }

        private async void BtnClean_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;

            long selectedBytes = 0;
            int selectedFiles = 0;
            int selectedCount = 0;
            bool includesRecycleBin = false;
            StringBuilder listText = new StringBuilder();

            for (int i = 0; i < _categories.Count; i++)
            {
                if (_categories[i].IsSelected)
                {
                    selectedCount++;
                    selectedBytes += _categories[i].SizeBytes;
                    selectedFiles += _categories[i].FileCount;
                    listText.AppendLine(string.Format("  • {0} ({1})", _categories[i].Name, _categories[i].FormattedSize));
                    if (_categories[i].Kind == CategoryKind.RecycleBin)
                    {
                        includesRecycleBin = true;
                    }
                }
            }

            if (selectedCount == 0)
            {
                MessageBox.Show(this, "Selecciona al menos una categoría para limpiar.", "Sin selección",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string warning = includesRecycleBin
                ? "\n\nADVERTENCIA: La Papelera de reciclaje se vaciará de forma permanente."
                : string.Empty;

            string confirmMsg = string.Format(
                "Se limpiarán las siguientes categorías:\n\n{0}\nEspacio estimado a liberar: {1} ({2:N0} archivos).\nLos archivos en uso por Windows se omitirán de forma segura.{3}\n\n¿Deseas continuar?",
                listText.ToString(),
                CleanerEngine.FormatBytes(selectedBytes),
                selectedFiles,
                warning);

            MessageBoxResult res = MessageBox.Show(this, confirmMsg, "Confirmar limpieza",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);

            if (res != MessageBoxResult.Yes)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            _progressBar.Value = 0;
            SetBusy(true, "Limpiando archivos temporales...");
            AppendLog("Iniciando limpieza de categorías seleccionadas...");

            IProgress<ScanProgressInfo> progress = new Progress<ScanProgressInfo>(delegate(ScanProgressInfo info)
            {
                _progressBar.Value = info.Percentage;
                if (!string.IsNullOrEmpty(info.Message))
                {
                    _lblStatus.Text = info.Message;
                }
                if (!string.IsNullOrEmpty(info.LogLine))
                {
                    AppendLog(info.LogLine);
                }
            });

            try
            {
                CleanupSummary summary = await CleanerEngine.CleanCategoriesAsync(
                    _categories, GetSelectedMinimumAge(), progress, _cts.Token);

                _sessionFreedBytes += summary.TotalBytesFreed;
                _progressBar.Value = 100;

                string resultText = summary.WasCancelled
                    ? string.Format("Limpieza cancelada. Liberados {0} antes de cancelar.", CleanerEngine.FormatBytes(summary.TotalBytesFreed))
                    : string.Format("Limpieza completada en {0:N1} s. Liberados {1} ({2:N0} archivos eliminados, {3:N0} omitidos).",
                        summary.Elapsed.TotalSeconds,
                        CleanerEngine.FormatBytes(summary.TotalBytesFreed),
                        summary.FilesDeleted,
                        summary.ItemsSkipped);

                SetBusy(false, resultText);
                AppendLog(resultText);

                MessageBox.Show(this, resultText, "Limpieza finalizada", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                SetBusy(false, "Error durante la limpieza.");
                AppendLog("Error en limpieza: " + ex.Message);
                MessageBox.Show(this, "Ocurrió un error durante la limpieza:\n" + ex.Message, "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (_cts != null)
                {
                    _cts.Dispose();
                    _cts = null;
                }
                UpdateSummaryCards();
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_cts != null && !_cts.IsCancellationRequested)
            {
                _lblStatus.Text = "Cancelando operación...";
                _lblDupStatus.Text = "Cancelando operación...";
                _cts.Cancel();
            }
        }

        private void BtnElevate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                Application.Current.Shutdown();
            }
            catch (Win32Exception)
            {
                AppendLog("Elevación a Administrador cancelada por el usuario.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "No se pudo reiniciar como Administrador:\n" + ex.Message,
                    "Error de elevación", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnExport_Click(object sender, RoutedEventArgs e)
        {
            SaveFileDialog sfd = new SaveFileDialog
            {
                Title = "Exportar reporte de limpieza",
                Filter = "Archivo de texto (*.txt)|*.txt",
                FileName = string.Format("reporte-limpieza-{0}.txt", DateTime.Now.ToString("yyyyMMdd-HHmmss"))
            };

            if (sfd.ShowDialog(this) == true)
            {
                try
                {
                    File.WriteAllText(sfd.FileName, _logBuilder.ToString(), Encoding.UTF8);
                    AppendLog("Reporte exportado a: " + sfd.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "No se pudo guardar el reporte:\n" + ex.Message,
                        "Error al exportar", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }
}
