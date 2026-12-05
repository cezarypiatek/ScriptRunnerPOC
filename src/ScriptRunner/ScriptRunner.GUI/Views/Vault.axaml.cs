using System;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MsBox.Avalonia;
using ScriptRunner.GUI.ViewModels;
using Splat;

namespace ScriptRunner.GUI.Views
{
    public partial class Vault : Window
    {
        private readonly ScrollViewer _vaultEntriesScrollViewer;
        private readonly ItemsRepeater _vaultEntriesRepeater;
        private VaultEntry? _latestNewEntry;
        private bool _saveCompleted;

        public Vault()
        {
            InitializeComponent();

            _vaultEntriesScrollViewer = this.FindControl<ScrollViewer>("VaultEntriesScrollViewer")
                ?? throw new InvalidOperationException("The Vault entries scroll viewer could not be found.");
            _vaultEntriesRepeater = this.FindControl<ItemsRepeater>("VaultEntriesRepeater")
                ?? throw new InvalidOperationException("The Vault entries repeater could not be found.");
            DataContext = this.ViewModel = Locator.Current.GetService<VaultViewModel>()!;
            ViewModel.Entries.CollectionChanged += ScrollToNewEntry;
            Closing += SaveBeforeClosing;
            Opened += ShowLoadError;
#if DEBUG
            this.AttachDevTools();
#endif
        }

        public Vault(string vaultKey) : this()
        {
            Opened += (_, _) => Dispatcher.UIThread.Post(
                () => _ = ShowLinkedEntryAsync(vaultKey), DispatcherPriority.Loaded);
        }

        public VaultViewModel ViewModel { get; set; }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private void CloseVaultDialog(object? sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ScrollToNewEntry(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Add ||
                e.NewItems?[0] is not VaultEntry newEntry)
            {
                return;
            }

            _latestNewEntry = newEntry;
            Dispatcher.UIThread.Post(() =>
            {
                _vaultEntriesScrollViewer.ScrollToEnd();
                _ = HighlightEntryAsync(newEntry, "vaultKeyInput");
            }, DispatcherPriority.Loaded);
        }

        private async Task ShowLinkedEntryAsync(string vaultKey)
        {
            if (ViewModel.LoadError is not null)
                return;

            var matches = ViewModel.Entries.Where(entry =>
                string.Equals(entry.Name, vaultKey, StringComparison.Ordinal)).ToList();
            if (matches.Count != 1)
            {
                var message = MessageBoxManager.GetMessageBoxStandard(
                    "Cannot find Vault entry",
                    matches.Count == 0 ? "The linked Vault entry could not be found." :
                        "More than one Vault entry has this key. Resolve the duplicate keys first.",
                    icon: MsBox.Avalonia.Enums.Icon.Warning);
                await message.ShowWindowDialogAsync(this);
                return;
            }

            var entry = matches[0];
            var index = ViewModel.FilteredEntries.ToList().IndexOf(entry);
            if (index >= 0)
            {
                _vaultEntriesRepeater.GetOrCreateElement(index).BringIntoView();
                await HighlightEntryAsync(entry, "vaultSecretInput");
            }
        }

        private async Task HighlightEntryAsync(VaultEntry newEntry, string inputClass)
        {
            // Let the scroll and repeater layout finish before drawing attention to the new row.
            await Task.Delay(150);

            var index = ViewModel.FilteredEntries.ToList().IndexOf(newEntry);
            if (index < 0 || _vaultEntriesRepeater.TryGetElement(index) is not Border entryBorder)
            {
                return;
            }

            entryBorder.Classes.Add("newEntry");
            if (inputClass != "vaultKeyInput" || ReferenceEquals(_latestNewEntry, newEntry))
            {
                entryBorder.GetVisualDescendants().OfType<TextBox>()
                    .FirstOrDefault(textBox => textBox.Classes.Contains(inputClass))?.Focus();
            }
            await Task.Delay(1700);
            entryBorder.Classes.Remove("newEntry");
        }

        private async void SaveBeforeClosing(object? sender, WindowClosingEventArgs e)
        {
            if (_saveCompleted)
            {
                return;
            }

            e.Cancel = true;
            if (ViewModel.LoadError is not null)
            {
                _saveCompleted = true;
                Close();
                return;
            }
            try
            {

                if (!ViewModel.TrySaveVault(out var validationError))
                {
                    var validationMessage = MessageBoxManager.GetMessageBoxStandard(
                        "Cannot save Vault",
                        validationError ?? "The Vault contains invalid entries.",
                        icon: MsBox.Avalonia.Enums.Icon.Warning);
                    await validationMessage.ShowWindowDialogAsync(this);
                    return;
                }

                _saveCompleted = true;
                Close();
            }
            catch (Exception exception)
            {
                var errorMessage = MessageBoxManager.GetMessageBoxStandard(
                    "Cannot save Vault",
                    $"The Vault could not be saved. {exception.Message}",
                    icon: MsBox.Avalonia.Enums.Icon.Error);
                await errorMessage.ShowWindowDialogAsync(this);
            }
        }

        private async void ShowLoadError(object? sender, EventArgs e)
        {
            if (ViewModel.LoadError is null)
            {
                return;
            }

            var errorMessage = MessageBoxManager.GetMessageBoxStandard(
                "Cannot open Vault",
                ViewModel.LoadError,
                icon: MsBox.Avalonia.Enums.Icon.Error);
            await errorMessage.ShowWindowDialogAsync(this);
        }
    }
}
