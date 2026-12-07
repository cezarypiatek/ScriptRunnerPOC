using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Linq;
using System.Text.Json.Serialization;
using DynamicData;
using DynamicData.Binding;
using ReactiveUI;
using ScriptRunner.GUI.Infrastructure;
using ScriptRunner.GUI.Settings;

namespace ScriptRunner.GUI.ViewModels
{
    public class VaultViewModel : ViewModelBase
    {
        private readonly Func<IReadOnlyList<VaultEntry>> _readEntries;
        private readonly Action<List<VaultEntry>> _writeEntries;
        private readonly ReadOnlyObservableCollection<VaultEntry> _filteredEntries;
        private readonly Func<List<VaultBinding>> _readBindings;
        private readonly Action<VaultBinding> _removeBinding;
        private string? _keyFilter;
        private VaultEntry? _selectedEntry;
        private VaultEntry? _draft;
        private bool _isNewEntry;
        private string? _errorMessage;
        private string? _statusMessage;

        public ObservableCollection<VaultEntry> Entries { get; } = new();
        public ObservableCollection<VaultBinding> Bindings { get; } = new();
        public bool HasBindings => Bindings.Count > 0;
        public bool BindingsLoaded { get; private set; }
        public bool NoBindings => BindingsLoaded && !HasBindings;
        public ReadOnlyObservableCollection<VaultEntry> FilteredEntries => _filteredEntries;
        public string? LoadError { get; }
        public bool CanManageEntries => LoadError is null;
        public string? KeyFilter
        {
            get => _keyFilter;
            set => this.RaiseAndSetIfChanged(ref _keyFilter, value);
        }
        public VaultEntry? SelectedEntry
        {
            get => _selectedEntry;
            set
            {
                if (ReferenceEquals(_selectedEntry, value) || HasUnsavedChanges)
                    return;
                SetSelection(value);
            }
        }
        public VaultEntry? Draft => _draft;
        public bool IsNewEntry => _isNewEntry;
        public bool IsKeyReadOnly => !IsNewEntry;
        public bool HasEditor => Draft is not null;
        public bool HasUnsavedChanges => Draft is not null &&
            (IsNewEntry || Draft.Name != SelectedEntry?.Name ||
             Draft.Secret != SelectedEntry?.Secret || Draft.ExpiresAt != SelectedEntry?.ExpiresAt);
        public bool CanNavigate => CanManageEntries && !HasUnsavedChanges;
        public bool CanSave => CanManageEntries && HasUnsavedChanges;
        public bool CanDelete => CanNavigate && SelectedEntry is not null;
        public string EditorTitle => IsNewEntry ? "New entry" : "Entry details";
        public string? ErrorMessage
        {
            get => _errorMessage;
            private set => this.RaiseAndSetIfChanged(ref _errorMessage, value);
        }
        public string? StatusMessage
        {
            get => _statusMessage;
            private set => this.RaiseAndSetIfChanged(ref _statusMessage, value);
        }

        public VaultViewModel() : this(() => Array.Empty<VaultEntry>(), _ => { }) { }
        public VaultViewModel(VaultProvider vaultProvider)
            : this(vaultProvider.ReadFromVault, vaultProvider.UpdateVault,
                AppSettingsService.LoadVaultBindings, AppSettingsService.RemoveVaultBinding) { }

        internal VaultViewModel(Func<IReadOnlyList<VaultEntry>> readEntries, Action<List<VaultEntry>> writeEntries,
            Func<List<VaultBinding>>? readBindings = null, Action<VaultBinding>? removeBinding = null)
        {
            _readEntries = readEntries;
            _writeEntries = writeEntries;
            _readBindings = readBindings ?? (() => new List<VaultBinding>());
            _removeBinding = removeBinding ?? (_ => { });
            Entries.ToObservableChangeSet()
                .AutoRefresh(entry => entry.Name)
                .Filter(this.WhenAnyValue(vm => vm.KeyFilter)
                    .Select(filter => new Func<VaultEntry, bool>(entry =>
                        string.IsNullOrWhiteSpace(filter) ||
                        entry.Name?.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase) == true)))
                .WhereReasonsAreNot(ListChangeReason.Refresh)
                .Select(changes => new ChangeSet<VaultEntry>(changes.Where(change =>
                    change.Reason != ListChangeReason.Replace ||
                    !ReferenceEquals(change.Item.Current, change.Item.Previous.Value))))
                .NotEmpty()
                .ObserveOn(RxApp.MainThreadScheduler)
                .Bind(out _filteredEntries)
                .Subscribe();
            try
            {
                foreach (var entry in _readEntries().Where(entry => !VaultKeyPolicy.IsInternal(entry.Name)))
                    Entries.Add(entry);
            }
            catch (Exception exception)
            {
                Entries.Clear();
                LoadError = $"The Vault could not be read. The original file will not be modified. {exception.Message}";
                ErrorMessage = LoadError;
            }
        }

        private static VaultEntry Copy(VaultEntry entry) => new()
        {
            Name = entry.Name, Secret = entry.Secret, ExpiresAt = entry.ExpiresAt
        };

        private void SetSelection(VaultEntry? entry)
        {
            _selectedEntry = entry;
            this.RaisePropertyChanged(nameof(SelectedEntry));
            SetDraft(entry is null ? null : Copy(entry), false);
            RefreshBindings();
        }

        private void RefreshBindings()
        {
            Bindings.Clear();
            BindingsLoaded = true;
            if (_selectedEntry?.Name is { } key)
            {
                try
                {
                    foreach (var binding in _readBindings().Where(binding => binding.VaultKey == key)
                                 .OrderBy(binding => binding.ActionName).ThenBy(binding => binding.ParameterSetName)
                                 .ThenBy(binding => binding.ParameterName))
                        Bindings.Add(binding);
                }
                catch (Exception exception)
                {
                    BindingsLoaded = false;
                    ErrorMessage = $"Vault bindings could not be read. {exception.Message}";
                }
            }
            this.RaisePropertyChanged(nameof(HasBindings));
            this.RaisePropertyChanged(nameof(BindingsLoaded));
            this.RaisePropertyChanged(nameof(NoBindings));
        }

        public void UnlinkBinding(VaultBinding binding)
        {
            if (!Bindings.Contains(binding)) return;
            try
            {
                _removeBinding(binding);
                RefreshBindings();
                if (BindingsLoaded)
                {
                    ErrorMessage = null;
                    StatusMessage = "Binding removed.";
                }
            }
            catch (Exception exception)
            {
                ErrorMessage = $"The binding could not be removed. {exception.Message}";
            }
        }

        private void SetDraft(VaultEntry? draft, bool isNew)
        {
            if (_draft is not null)
                _draft.PropertyChanged -= DraftChanged;
            _draft = draft;
            _isNewEntry = isNew;
            if (_draft is not null)
                _draft.PropertyChanged += DraftChanged;
            ErrorMessage = LoadError;
            StatusMessage = null;
            this.RaisePropertyChanged(nameof(Draft));
            NotifyEditorState();
        }

        private void DraftChanged(object? sender, PropertyChangedEventArgs args)
        {
            ErrorMessage = LoadError;
            StatusMessage = null;
            NotifyEditorState();
        }

        private void NotifyEditorState()
        {
            this.RaisePropertyChanged(nameof(IsNewEntry));
            this.RaisePropertyChanged(nameof(IsKeyReadOnly));
            this.RaisePropertyChanged(nameof(HasEditor));
            this.RaisePropertyChanged(nameof(HasUnsavedChanges));
            this.RaisePropertyChanged(nameof(CanNavigate));
            this.RaisePropertyChanged(nameof(CanSave));
            this.RaisePropertyChanged(nameof(CanDelete));
            this.RaisePropertyChanged(nameof(EditorTitle));
        }

        public void AddNewVaultEntry()
        {
            if (!CanNavigate) return;
            KeyFilter = null;
            _selectedEntry = null;
            this.RaisePropertyChanged(nameof(SelectedEntry));
            SetDraft(new VaultEntry(), true);
            RefreshBindings();
        }

        public void CancelEditing() => SetSelection(_selectedEntry);
        public void ClearDraftExpiry() => Draft?.ClearExpiry();

        public bool TrySaveEntry()
        {
            if (!CanManageEntries || Draft is null) return false;
            if (string.IsNullOrWhiteSpace(Draft.Name))
            {
                ErrorMessage = "Enter a key name.";
                return false;
            }
            if (VaultKeyPolicy.IsInternal(Draft.Name))
            {
                ErrorMessage = "Keys beginning with '!' are reserved for ScriptRunner.";
                return false;
            }
            if (!IsNewEntry && Draft.Name != SelectedEntry?.Name)
            {
                ErrorMessage = "The key name cannot be changed after saving.";
                return false;
            }
            if (Entries.Any(entry => !ReferenceEquals(entry, SelectedEntry) && entry.Name == Draft.Name))
            {
                ErrorMessage = "A Vault entry with this key already exists.";
                return false;
            }

            var savedEntry = Copy(Draft);
            var candidates = Entries.Where(entry => !ReferenceEquals(entry, SelectedEntry)).ToList();
            candidates.Add(savedEntry);
            if (!TryPersist(candidates)) return false;

            if (IsNewEntry)
            {
                Entries.Add(savedEntry);
                SetSelection(savedEntry);
            }
            else
            {
                // Keep list selection and row identity stable after a successful write.
                _selectedEntry!.Secret = savedEntry.Secret;
                _selectedEntry.ExpiresAt = savedEntry.ExpiresAt;
                SetSelection(_selectedEntry);
            }
            StatusMessage = "Entry saved.";
            return true;
        }

        public bool TryDeleteSelectedEntry()
        {
            if (!CanDelete) return false;
            var entry = _selectedEntry!;
            if (!TryPersist(Entries.Where(item => !ReferenceEquals(item, entry)).ToList())) return false;
            SetSelection(null);
            Entries.Remove(entry);
            StatusMessage = "Entry deleted.";
            return true;
        }

        private bool TryPersist(List<VaultEntry> publicEntries)
        {
            try
            {
                // Preserve the latest managed secrets, which are hidden from this editor.
                var internalEntries = _readEntries()
                    .Where(entry => VaultKeyPolicy.IsInternal(entry.Name))
                    .GroupBy(entry => entry.Name!, StringComparer.Ordinal)
                    .Select(group => group.Last());
                _writeEntries(publicEntries.Concat(internalEntries).ToList());
                ErrorMessage = null;
                return true;
            }
            catch (Exception exception)
            {
                ErrorMessage = $"The Vault could not be saved. {exception.Message}";
                return false;
            }
        }
    }

    public class VaultEntry : ReactiveObject
    {
        private string? _name;
        private string? _secret;
        private DateTimeOffset? _expiresAt;
        private decimal? _validForDays;
        private bool _isApplyingValidityPeriod;

        public string? Name
        {
            get => _name;
            set => this.RaiseAndSetIfChanged(ref _name, value);
        }

        public string? Secret
        {
            get => _secret;
            set => this.RaiseAndSetIfChanged(ref _secret, value);
        }

        public DateTimeOffset? ExpiresAt
        {
            get => _expiresAt;
            set
            {
                this.RaiseAndSetIfChanged(ref _expiresAt, value?.Date);
                if (!_isApplyingValidityPeriod)
                {
                    _validForDays = _expiresAt is { } expiry
                        ? Math.Max(0, (decimal)(expiry.Date - DateTimeOffset.Now.Date).TotalDays)
                        : null;
                    this.RaisePropertyChanged(nameof(ValidForDays));
                }
                this.RaisePropertyChanged(nameof(IsExpired));
                this.RaisePropertyChanged(nameof(HasExpiry));
                this.RaisePropertyChanged(nameof(ExpiryDisplay));
            }
        }

        [JsonIgnore]
        public decimal? ValidForDays
        {
            get => _validForDays;
            set
            {
                this.RaiseAndSetIfChanged(ref _validForDays, value);
                if (value is >= 0)
                {
                    _isApplyingValidityPeriod = true;
                    try
                    {
                        ExpiresAt = DateTimeOffset.Now.Date.AddDays((double)decimal.Truncate(value.Value));
                    }
                    finally
                    {
                        _isApplyingValidityPeriod = false;
                    }
                }
            }
        }

        [JsonIgnore]
        public bool IsExpired => ExpiresAt is { } expiry && expiry.Date < DateTimeOffset.Now.Date;

        [JsonIgnore]
        public bool HasExpiry => ExpiresAt != null;

        [JsonIgnore]
        public string ExpiryDisplay => ExpiresAt is { } expiry
            ? $"{(IsExpired ? "EXPIRED ·" : "Expires")} {expiry:yyyy-MM-dd}"
            : "No expiry";

        public void ClearExpiry()
        {
            _validForDays = null;
            this.RaisePropertyChanged(nameof(ValidForDays));
            ExpiresAt = null;
        }
    }
}
