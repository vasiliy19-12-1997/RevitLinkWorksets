using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace RevitLinkWorksets
{
    internal sealed class AssignmentRow : INotifyPropertyChanged
    {
        private static readonly char[] ForbiddenNameCharacters = "{}[]|;<>?`~".ToCharArray();
        private readonly LinkSnapshot link;
        private readonly WorksetSuggestion suggestion;
        private readonly IReadOnlyDictionary<string, WorksetOption> targets;
        private string target;
        private bool apply;

        internal AssignmentRow(LinkSnapshot link, IReadOnlyDictionary<int, string> current,
            IReadOnlyDictionary<string, WorksetOption> targets, IReadOnlyList<string> choices, WorksetSuggestion suggestion)
        {
            this.link = link;
            this.suggestion = suggestion;
            this.targets = targets;
            target = suggestion.Name;
            Choices = choices;
            TypeWorkset = link.TypeWorkset < 0 ? "Поле недоступно" : NameOf(current, link.TypeWorkset);
            InstanceWorksets = link.Instances.Count == 0 ? "Экземпляров нет" :
                string.Join(Environment.NewLine, link.Instances.Values.GroupBy(id => id)
                    .OrderBy(group => NameOf(current, group.Key))
                    .Select(group => $"{NameOf(current, group.Key)} × {group.Count()}"));
            apply = suggestion.MatchedExisting && targets.TryGetValue(target, out WorksetOption workset) &&
                workset.IsOpen && (link.TypeWorkset != workset.Id || (link.Loaded && ChangeNeeded(workset.Id)));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public string FileName => link.Loaded ? link.Name : link.Name + " (выгружена)";
        public string TypeWorkset { get; }
        public string InstanceWorksets { get; }
        public IReadOnlyList<string> Choices { get; }

        public bool Apply
        {
            get => apply;
            set
            {
                if (apply == value)
                    return;
                apply = value;
                Notify(nameof(Apply));
            }
        }

        public string Target
        {
            get => target;
            set
            {
                if (target == value)
                    return;
                target = value ?? "";
                Notify(nameof(Target));
                Notify(nameof(Status));
            }
        }

        public string Status
        {
            get
            {
                string name = Target.Trim();
                if (name.Length == 0)
                    return suggestion.Name.Length == 0 ? suggestion.Reason : "Укажите назначение";
                if (targets.TryGetValue(name, out WorksetOption workset))
                {
                    if (!ChangeNeeded(workset.Id))
                        return "Уже назначен";
                    if (!workset.IsOpen)
                        return "Набор закрыт в сеансе";
                    return name == suggestion.Name ? suggestion.Reason : "Существующий набор";
                }
                return IsValidName(name) ? "Будет создан набор" : "Недопустимое имя";
            }
        }

        internal bool CreatesWorkset => IsValidName(Target.Trim()) && !targets.ContainsKey(Target.Trim());

        internal bool HasPendingAssignment
        {
            get
            {
                string name = Target.Trim();
                return targets.TryGetValue(name, out WorksetOption workset)
                    ? ChangeNeeded(workset.Id)
                    : IsValidName(name);
            }
        }

        internal AssignmentRequest BuildRequest()
        {
            string name = Target.Trim();
            if (targets.TryGetValue(name, out WorksetOption workset))
                return new AssignmentRequest(link, workset.Name);
            return IsValidName(name) ? new AssignmentRequest(link, name) : null;
        }

        private bool ChangeNeeded(int id) => link.TypeWorkset != id || link.Instances.Values.Any(value => value != id);

        private static bool IsValidName(string name) => name.Length > 0 && name.IndexOfAny(ForbiddenNameCharacters) < 0
            && !name.Any(char.IsControl);

        private static string NameOf(IReadOnlyDictionary<int, string> current, int id)
        {
            return current.TryGetValue(id, out string name) ? name : $"Набор ID {id}";
        }

        private void Notify(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    public partial class AssignmentWindow : Window
    {
        private readonly List<AssignmentRow> rows;
        private bool updatingSelection;

        internal AssignmentWindow(IReadOnlyList<LinkSnapshot> links, IEnumerable<WorksetOption> current,
            IReadOnlyList<WorksetOption> targets, IReadOnlyList<WorksetSuggestion> suggestions)
        {
            InitializeComponent();
            var currentNames = current.ToDictionary(workset => workset.Id, workset => workset.Name);
            var byName = targets.ToDictionary(workset => workset.Name, StringComparer.OrdinalIgnoreCase);
            string[] choices = targets.Select(workset => workset.Name).ToArray();
            rows = links.Select((link, index) => new AssignmentRow(link, currentNames,
                byName, choices, suggestions[index])).ToList();
            PreviewGrid.ItemsSource = rows;
            foreach (AssignmentRow row in rows)
                row.PropertyChanged += RowPropertyChanged;
            RefreshSelectAll();
        }

        internal IReadOnlyList<AssignmentRequest> Requests { get; private set; }

        private void SelectNewClick(object sender, RoutedEventArgs args)
        {
            SetSelection(row => row.Apply || row.CreatesWorkset);
        }

        private void SelectAllClick(object sender, RoutedEventArgs args)
        {
            bool select = rows.Any(row => !row.Apply && row.HasPendingAssignment);
            SetSelection(row => select && row.HasPendingAssignment);
        }

        private void SetSelection(Func<AssignmentRow, bool> selected)
        {
            updatingSelection = true;
            try
            {
                foreach (AssignmentRow row in rows)
                    row.Apply = selected(row);
            }
            finally
            {
                updatingSelection = false;
                RefreshSelectAll();
            }
        }

        private void RowPropertyChanged(object sender, PropertyChangedEventArgs args)
        {
            if (!updatingSelection && (args.PropertyName == nameof(AssignmentRow.Apply) ||
                args.PropertyName == nameof(AssignmentRow.Target)))
                RefreshSelectAll();
        }

        private void RefreshSelectAll()
        {
            int pending = 0;
            int selected = 0;
            bool anyMarked = false;
            foreach (AssignmentRow row in rows)
            {
                anyMarked |= row.Apply;
                if (!row.HasPendingAssignment)
                    continue;

                pending++;
                if (row.Apply)
                    selected++;
            }

            SelectAllAssignments.IsEnabled = pending > 0 || anyMarked;
            SelectAllAssignments.IsChecked = pending > 0 && selected == pending ? true
                : anyMarked ? (bool?)null : false;
        }

        private void ApplyClick(object sender, RoutedEventArgs args)
        {
            var selected = rows.Where(row => row.Apply).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(this, "Отметьте связи, которые нужно распределить.", Title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var requests = new List<AssignmentRequest>();
            foreach (AssignmentRow row in selected)
            {
                AssignmentRequest request = row.BuildRequest();
                if (request == null)
                {
                    PreviewGrid.SelectedItem = row;
                    PreviewGrid.ScrollIntoView(row);
                    MessageBox.Show(this, $"Выберите рабочий набор или введите допустимое имя для связи «{row.FileName}».",
                        Title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                requests.Add(request);
            }

            Requests = requests;
            DialogResult = true;
        }

        internal static void ShowReport(IntPtr owner, AssignmentReport report)
        {
            var done = new Button
            {
                Content = "Закрыть", IsDefault = true, IsCancel = true, MinWidth = 94,
                Padding = new Thickness(10, 5, 10, 5), HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            var detail = new TextBox
            {
                Text = string.Join(Environment.NewLine, report.Details), TextWrapping = TextWrapping.Wrap,
                IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(6)
            };
            var summary = new TextBlock
            {
                Text = $"Изменено типов: {report.Types}. Экземпляров: {report.Instances}. " +
                    $"Создано наборов: {report.Created}. Ошибок: {report.Failed}.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
            };
            var panel = new DockPanel { Margin = new Thickness(16) };
            DockPanel.SetDock(summary, Dock.Top);
            DockPanel.SetDock(done, Dock.Bottom);
            panel.Children.Add(summary);
            panel.Children.Add(done);
            panel.Children.Add(detail);
            var window = new Window
            {
                Title = "Результат распределения связей", Width = 790, Height = 340,
                MinWidth = 430, MinHeight = 210, Content = panel,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
            };
            new WindowInteropHelper(window).Owner = owner;
            window.ShowDialog();
        }
    }
}
