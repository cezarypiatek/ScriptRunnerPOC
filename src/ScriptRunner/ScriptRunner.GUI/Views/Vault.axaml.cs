using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
using ScriptRunner.GUI.ViewModels;
using ScriptRunner.GUI.Settings;
using Splat;
using MessageIcon = MsBox.Avalonia.Enums.Icon;

namespace ScriptRunner.GUI.Views
{
    public partial class Vault : Window
    {
        private bool _allowClose;
        private bool _closePromptOpen;
        private bool _deletePromptOpen;

        public Vault()
        {
            AvaloniaXamlLoader.Load(this);
            DataContext = ViewModel = Locator.Current.GetService<VaultViewModel>()!;
            Closing += ConfirmBeforeClosing;
#if DEBUG
            this.AttachDevTools();
#endif
        }

        public Vault(string vaultKey) : this()
        {
            Opened += (_, _) => Dispatcher.UIThread.Post(
                () => _ = ShowLinkedEntryAsync(vaultKey), DispatcherPriority.Loaded);
        }

        public VaultViewModel ViewModel { get; }

        private void AddEntry(object? sender, RoutedEventArgs e)
        {
            ViewModel.AddNewVaultEntry();
            this.FindControl<TextBox>("KeyInput")?.Focus();
        }

        private void SaveEntry(object? sender, RoutedEventArgs e)
        {
            if (ViewModel.TrySaveEntry())
                this.FindControl<ListBox>("EntriesList")?.ScrollIntoView(ViewModel.SelectedEntry);
        }
        private void UnlinkBinding(object? sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is VaultBinding binding)
                ViewModel.UnlinkBinding(binding);
        }

        private void CancelEditing(object? sender, RoutedEventArgs e) => ViewModel.CancelEditing();
        private void ClearExpiry(object? sender, RoutedEventArgs e) => ViewModel.ClearDraftExpiry();

        private async void DeleteEntry(object? sender, RoutedEventArgs e)
        {
            if (_deletePromptOpen || !ViewModel.CanDelete) return;
            _deletePromptOpen = true;
            try
            {
                var result = await MessageBoxManager.GetMessageBoxStandard(
                    "Delete Vault entry", $"Delete key '{ViewModel.SelectedEntry?.Name}'?",
                    ButtonEnum.YesNo, MessageIcon.Warning).ShowWindowDialogAsync(this);
                if (result == ButtonResult.Yes)
                    ViewModel.TryDeleteSelectedEntry();
            }
            finally { _deletePromptOpen = false; }
        }

        private async Task ShowLinkedEntryAsync(string vaultKey)
        {
            if (ViewModel.LoadError is not null) return;
            var matches = ViewModel.Entries.Where(entry =>
                string.Equals(entry.Name, vaultKey, StringComparison.Ordinal)).ToList();
            if (matches.Count != 1)
            {
                await MessageBoxManager.GetMessageBoxStandard(
                    "Cannot find Vault entry",
                    matches.Count == 0 ? "The linked Vault entry could not be found." :
                        "More than one Vault entry has this key. Resolve the duplicate keys first.",
                    icon: MessageIcon.Warning).ShowWindowDialogAsync(this);
                return;
            }
            ViewModel.SelectedEntry = matches[0];
            this.FindControl<ListBox>("EntriesList")?.ScrollIntoView(matches[0]);
            this.FindControl<TextBox>("SecretInput")?.Focus();
        }

        private async void ConfirmBeforeClosing(object? sender, WindowClosingEventArgs e)
        {
            if (_allowClose || !ViewModel.HasUnsavedChanges) return;
            e.Cancel = true;
            if (_closePromptOpen) return;
            _closePromptOpen = true;
            try
            {
                var result = await MessageBoxManager.GetMessageBoxStandard(
                    "Unsaved Vault changes", "Save changes before closing?",
                    ButtonEnum.YesNoCancel, MessageIcon.Warning).ShowWindowDialogAsync(this);
                if (result == ButtonResult.Cancel || result == ButtonResult.None) return;
                if (result == ButtonResult.Yes && !ViewModel.TrySaveEntry()) return;
                ViewModel.CancelEditing();
                _allowClose = true;
                Close();
            }
            finally { _closePromptOpen = false; }
        }
    }
}
