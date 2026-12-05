using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Security.Principal;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using CliWrap;
using DynamicData;
using MsBox.Avalonia;
using ReactiveUI;
using ScriptRunner.GUI.BackgroundTasks;
using ScriptRunner.GUI.Infrastructure;
using ScriptRunner.GUI.Infrastructure.DataProtection;
using ScriptRunner.GUI.ScriptConfigs;
using ScriptRunner.GUI.ScriptReader;
using ScriptRunner.GUI.Services;
using ScriptRunner.GUI.Settings;
using ScriptRunner.GUI.Views;

namespace ScriptRunner.GUI.ViewModels;

public class MainWindowViewModel : ReactiveObject
{
    private static readonly SolidColorBrush ParameterBrush = new SolidColorBrush(new Color(255, 52, 215, 153));
    public const string AllCategoryFilter = "All";
    public const string FavoritesCategoryFilter = "__favorites__";
    public const string RecentCategoryFilter = "__recent__";

    private readonly HashSet<string> _favoriteActionKeys;
    private readonly HashSet<FavoritePreset> _favoritePresets;

    public bool IsScriptListVisible
    {
        get => _isScriptListVisible;
        set => this.RaiseAndSetIfChanged(ref _isScriptListVisible, value);
    }

    private bool _isScriptListVisible;


    public bool IsStatisticsVisible
    {
        get => _isStatisticsVisible;
        set => this.RaiseAndSetIfChanged(ref _isStatisticsVisible, value);
    }

    private bool _isStatisticsVisible;

    public bool IsLoadingConfig
    {
        get => _isLoadingConfig;
        set
        {
            this.RaiseAndSetIfChanged(ref _isLoadingConfig, value);
            UpdateIsAnyRefreshInProgress();
        }
    }

    private bool _isLoadingConfig;

    public bool IsRefreshingAppUpdates
    {
        get => _isRefreshingAppUpdates;
        set
        {
            this.RaiseAndSetIfChanged(ref _isRefreshingAppUpdates, value);
            UpdateIsAnyRefreshInProgress();
        }
    }

    private bool _isRefreshingAppUpdates;

    public bool IsRefreshingRepositories
    {
        get => _isRefreshingRepositories;
        set
        {
            this.RaiseAndSetIfChanged(ref _isRefreshingRepositories, value);
            UpdateIsAnyRefreshInProgress();
        }
    }

    private bool _isRefreshingRepositories;

    public bool IsAnyRefreshInProgress
    {
        get => _isAnyRefreshInProgress;
        private set => this.RaiseAndSetIfChanged(ref _isAnyRefreshInProgress, value);
    }

    private bool _isAnyRefreshInProgress;

    private bool _isMcpRunning;
    public bool IsMcpRunning
    {
        get => _isMcpRunning;
        set => this.RaiseAndSetIfChanged(ref _isMcpRunning, value);
    }

    private void UpdateIsAnyRefreshInProgress()
    {
        IsAnyRefreshInProgress = IsRefreshingAppUpdates || IsRefreshingRepositories || IsLoadingConfig;
    }

    public StatisticsViewModel Statistics { get; private set; }

    public bool IsSideBoxVisible => _isSideBoxVisible.Value;


    private readonly ObservableAsPropertyHelper<bool> _isSideBoxVisible; 


    

    public IReactiveCommand SaveAsPredefinedCommand { get; set; }

    public ReactiveCommand<TaggedScriptConfig, Unit> SelectActionCommand { get; set; }
    public ReactiveCommand<Unit, Unit> ToggleFavoriteCommand { get; set; }
    public ReactiveCommand<Unit, Unit> TogglePresetFavoriteCommand { get; set; }

    private readonly ParamsPanelFactory _paramsPanelFactory;
    private readonly VaultProvider _vaultProvider;

    /// <summary>
    /// Contains panels with generated controls for every defined action
    /// </summary>
    private ObservableCollection<Panel> _actionParametersPanel;
    public ObservableCollection<Panel> ActionParametersPanel
    {
        get => _actionParametersPanel;
        private set => this.RaiseAndSetIfChanged(ref _actionParametersPanel, value);
    }

    /// <summary>
    /// Contains list of actions defined in json file
    /// </summary>
    public List<ScriptConfig> Actions
    {
        get => _actions;
        set => this.RaiseAndSetIfChanged(ref _actions, value);
    }


    public string ActionFilter
    {
        get => _actionFilter;
        set => this.RaiseAndSetIfChanged(ref _actionFilter, value);
    }

    private string _actionFilter;

    public string SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set
        {
            if (_selectedCategoryFilter == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _selectedCategoryFilter, value);
            UpdateCategoryFilterStates();
            this.RaisePropertyChanged(nameof(IsFavoritesFilterSelected));
            this.RaisePropertyChanged(nameof(IsRecentFilterSelected));
            this.RaisePropertyChanged(nameof(IsCategoryFilterSelected));
            this.RaisePropertyChanged(nameof(CategoryFilterButtonText));
        }
    }

    private string _selectedCategoryFilter = AllCategoryFilter;

    public bool IsFavoritesFilterSelected => SelectedCategoryFilter == FavoritesCategoryFilter;
    public bool IsRecentFilterSelected => SelectedCategoryFilter == RecentCategoryFilter;
    public bool IsCategoryFilterSelected =>
        SelectedCategoryFilter != AllCategoryFilter &&
        SelectedCategoryFilter != FavoritesCategoryFilter &&
        SelectedCategoryFilter != RecentCategoryFilter;
    public string CategoryFilterButtonText => IsCategoryFilterSelected ? SelectedCategoryFilter : "Filters";

    private readonly ObservableAsPropertyHelper<IEnumerable<CategoryFilterOption>> _availableCategories;
    public IEnumerable<CategoryFilterOption> AvailableCategories => _availableCategories.Value;

    private int _favoriteActionsRevision;
    public int FavoriteActionsRevision
    {
        get => _favoriteActionsRevision;
        private set => this.RaiseAndSetIfChanged(ref _favoriteActionsRevision, value);
    }

    private int _recentActionsRevision;
    public int RecentActionsRevision
    {
        get => _recentActionsRevision;
        private set => this.RaiseAndSetIfChanged(ref _recentActionsRevision, value);
    }

    private readonly ObservableAsPropertyHelper<IEnumerable<TaggedScriptConfig>> _filteredActionList;
    public IEnumerable<TaggedScriptConfig> FilteredActionList => _filteredActionList.Value;

    // Base action count (unique ScriptConfig items)
    private readonly ObservableAsPropertyHelper<int> _baseActionCount;
    public int BaseActionCount => _baseActionCount.Value;

    private readonly ObservableAsPropertyHelper<int> _filteredBaseActionCount;
    public int FilteredBaseActionCount => _filteredBaseActionCount.Value;

    private readonly ObservableAsPropertyHelper<string> _baseActionCountText;
    public string BaseActionCountText => _baseActionCountText.Value;

    // Parameter set count (including all predefined argument sets)
    private readonly ObservableAsPropertyHelper<int> _parameterSetCount;
    public int ParameterSetCount => _parameterSetCount.Value;

    private readonly ObservableAsPropertyHelper<int> _filteredParameterSetCount;
    public int FilteredParameterSetCount => _filteredParameterSetCount.Value;

    private readonly ObservableAsPropertyHelper<string> _parameterSetCountText;
    public string ParameterSetCountText => _parameterSetCountText.Value;



    
    public ObservableCollection<RunningJobViewModel> RunningJobs { get; set; } = new();

    private bool _hasRunningJobs;
    public bool HasRunningJobs
    {
        get => _hasRunningJobs;
        private set => this.RaiseAndSetIfChanged(ref _hasRunningJobs, value);
    }

    public RunningJobViewModel SelectedRunningJob
    {
        get => _selectedRunningJob;
        set => this.RaiseAndSetIfChanged(ref _selectedRunningJob, value);
    }
  
    private bool _isActionSelected;
    public bool IsActionSelected
    {
        get => _isActionSelected;
        set => this.RaiseAndSetIfChanged(ref _isActionSelected, value);
    }

    private bool _installAvailable;
    public bool InstallAvailable
    {
        get => _installAvailable;
        set => this.RaiseAndSetIfChanged(ref _installAvailable, value);
    }

    private bool _hasParams;
    public bool HasParams
    {
        get => _hasParams;
        private set => this.RaiseAndSetIfChanged(ref _hasParams, value);
    }

    private object? _selectedActionOrGroup;
    
    public object? SelectedActionOrGroup
    {
        get => _selectedActionOrGroup;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedActionOrGroup, value);
            if (value is TaggedScriptConfig {Config: var scriptConfig, ArgumentSet: var argumentSet})
            {
                SelectedAction = scriptConfig;
                if (argumentSet != null)
                {
                    SelectedArgumentSet = argumentSet;
                }
            }
        }
    }

    public ScriptConfig? SelectedAction
    {
        get => _selectedAction;
        set
        {
            if (value == null || _selectedAction == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _selectedAction, value);
            SelectedArgumentSet = value.PredefinedArgumentSets.FirstOrDefault();
            InstallAvailable = string.IsNullOrWhiteSpace(value.InstallCommand) == false;
            SelectedActionInstalled = InstallAvailable == false || IsActionInstalled(value.Name);
            IsActionSelected = true;
            HasParams = value.Params.Any();
            IsSelectedActionFavorite = _favoriteActionKeys.Contains(value.FullName);
        }
    }

    private bool _isSelectedActionFavorite;
    public bool IsSelectedActionFavorite
    {
        get => _isSelectedActionFavorite;
        private set
        {
            this.RaiseAndSetIfChanged(ref _isSelectedActionFavorite, value);
            this.RaisePropertyChanged(nameof(SelectedActionFavoriteIcon));
            this.RaisePropertyChanged(nameof(SelectedActionFavoriteColor));
            this.RaisePropertyChanged(nameof(SelectedActionFavoriteToolTip));
            RaisePresetFavoriteChanged();
        }
    }

    public bool IsSelectedPresetFavorite => SelectedAction is { } action && SelectedArgumentSet is { } preset && IsPresetFavorite(action.FullName, preset.Description);
    public string SelectedPresetFavoriteIcon => IsSelectedPresetFavorite ? "fas fa-star" : "far fa-star";
    public string SelectedPresetFavoriteColor => IsSelectedPresetFavorite ? "#FFD166" : "#A0A0A0";
    public string SelectedPresetFavoriteToolTip => IsSelectedPresetFavorite ? "Remove from favorites" : "Add to favorites";
    private bool IsPresetFavorite(string actionKey, string presetName) => presetName == DefaultParameterSetName
        ? _favoriteActionKeys.Contains(actionKey) : _favoritePresets.Contains(new FavoritePreset(actionKey, presetName));
    private void RaisePresetFavoriteChanged()
    {
        if (SelectedAction is { } action)
        {
            foreach (var preset in action.PredefinedArgumentSets)
                preset.IsFavorite = IsPresetFavorite(action.FullName, preset.Description);
        }
        this.RaisePropertyChanged(nameof(IsSelectedPresetFavorite));
        this.RaisePropertyChanged(nameof(SelectedPresetFavoriteIcon));
        this.RaisePropertyChanged(nameof(SelectedPresetFavoriteColor));
        this.RaisePropertyChanged(nameof(SelectedPresetFavoriteToolTip));
    }

    public string SelectedActionFavoriteIcon => IsSelectedActionFavorite ? "fas fa-star" : "far fa-star";
    public string SelectedActionFavoriteColor => IsSelectedActionFavorite ? "#FFD166" : "#A0A0A0";
    public string SelectedActionFavoriteToolTip => IsSelectedActionFavorite
        ? "Remove from favorites"
        : "Add to favorites";
    
    public KeyGesture SearchBoxHotKey
    {
        get
        {
            if (OperatingSystem.IsMacOS())
            {
                // Cmd+P
                return new KeyGesture(Key.P, KeyModifiers.Meta);
            }
            // Ctrl+P
            return new KeyGesture(Key.P, KeyModifiers.Control);
        }
    }

    private bool IsActionInstalled(string valueName)
    {
        if (AppSettingsService.Load().InstalledActions is { } installedActions && installedActions.TryGetValue(valueName, out var installInfo))
        {
            return installInfo.IsInstalled;
        }
        return false;
    }

    private void UpdateCategoryFilterStates()
    {
        if (_availableCategories?.Value == null)
        {
            return;
        }

        foreach (var category in _availableCategories.Value)
        {
            category.UpdateState(SelectedCategoryFilter);
        }
    }

    public bool ShowNewVersionAvailable
    {
        get => _showNewVersionAvailable;
        set => this.RaiseAndSetIfChanged(ref _showNewVersionAvailable, value);
    }

    private bool _showNewVersionAvailable;


    public ObservableCollection<OutdatedRepositoryModel> OutOfDateConfigRepositories { get; } = new();

    private readonly INotificationService? _notificationService;

    public MainWindowViewModel() : this(new ParamsPanelFactory(new VaultProvider(new NullDataProtector())), new VaultProvider(new NullDataProtector()), null)
    {
    }


    public MainWindowViewModel(ParamsPanelFactory paramsPanelFactory, VaultProvider vaultProvider, INotificationService? notificationService = null)
    {
        CompactedHistoryForCurrent = true;
        _notificationService = notificationService;
        _favoriteActionKeys = new HashSet<string>(
            AppSettingsService.Load().FavoriteActions ?? Enumerable.Empty<string>(),
            StringComparer.Ordinal);
        _favoritePresets = new HashSet<FavoritePreset>(AppSettingsService.Load().FavoritePresets ?? Enumerable.Empty<FavoritePreset>());
        this._configRepositoryUpdater = new ConfigRepositoryUpdater(new CliRepositoryClient(command =>
        {
            var tcs = new TaskCompletionSource<CliCommandOutputs>();
            Dispatcher.UIThread.Post(() =>
            {
                var job = new RunningJobViewModel
                {
                    Tile = $"Update repository",
                    ExecutedCommand = $"{command.Command} {command.Parameters}",
                };
                job.ExecutedCommandFormatted.AddRange(CreateSimpleFormattedCommand($"{command.Command} {command.Parameters}"));
                this.RunningJobs.Add(job);
                SelectedRunningJob = job;

                job.ExecutionCompleted += (sender, args) =>
                {
                    tcs.SetResult(new(job.RawOutput, job.RawErrorOutput));
                };        
                job.RunJob(command.Command, command.Parameters, command.WorkingDirectory, Array.Empty<InteractiveInputDescription>(), Array.Empty<TroubleshootingItem>());
            }); 
            return tcs.Task;
        }));
        IsScriptListVisible = true;
        SaveAsPredefinedCommand = ReactiveCommand.Create(() => { });
        SelectActionCommand = ReactiveCommand.Create<TaggedScriptConfig, Unit>(taggedScriptConfig =>
        {
            if (taggedScriptConfig.Config is { } scriptConfig)
            {
                SelectedAction = scriptConfig;
            }

            return Unit.Default;
        });
        ToggleFavoriteCommand = ReactiveCommand.Create(() =>
        {
            if (SelectedAction is not { } selectedAction)
            {
                return;
            }

            var isFavorite = !_favoriteActionKeys.Contains(selectedAction.FullName);
            if (isFavorite)
            {
                _favoriteActionKeys.Add(selectedAction.FullName);
            }
            else
            {
                _favoriteActionKeys.Remove(selectedAction.FullName);
            }

            AppSettingsService.SetActionFavorite(selectedAction.FullName, isFavorite);
            IsSelectedActionFavorite = isFavorite;
            FavoriteActionsRevision++;
        });
        TogglePresetFavoriteCommand = ReactiveCommand.Create(() =>
        {
            if (SelectedAction is not { } action || SelectedArgumentSet is not { } preset) return;
            if (preset.Description == DefaultParameterSetName)
            {
                ToggleFavoriteCommand.Execute().Subscribe();
                return;
            }
            var key = new FavoritePreset(action.FullName, preset.Description);
            var isFavorite = !_favoritePresets.Contains(key);
            if (isFavorite) _favoritePresets.Add(key);
            else _favoritePresets.Remove(key);
            AppSettingsService.SetPresetFavorite(key.ActionKey, key.PresetName, isFavorite);
            RaisePresetFavoriteChanged();
            FavoriteActionsRevision++;
        });
        _paramsPanelFactory = paramsPanelFactory;
        _vaultProvider = vaultProvider;
        this.appUpdater = new GithubUpdater();

        // Initialize Statistics ViewModel
        Statistics = new StatisticsViewModel(ExecutionLog);
        Statistics.ActionSelected
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(item =>
            {
                if (Actions.FirstOrDefault(x => x.Name == item.ActionName && x.SourceName == item.Source) is { } action)
                {
                    SelectedAction = action;
                    IsStatisticsVisible = false;
                    IsScriptListVisible = true;
                }
            });

        this.WhenAnyValue(x => x.IsScriptListVisible, x => x.IsStatisticsVisible)
            .Select(state => state.Item1 || state.Item2)
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.IsSideBoxVisible, out _isSideBoxVisible);

        RunningJobs.CollectionChanged += (_, _) => HasRunningJobs = RunningJobs.Count > 0;

        this.WhenAnyValue(x => x.IsScriptListVisible)
            .Where(x => x)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(b => IsStatisticsVisible = false);
        
        this.WhenAnyValue(x => x.IsStatisticsVisible)
            .Where(x => x)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(b => 
            { 
                IsScriptListVisible = false; 
                Statistics.RefreshStatistics();
            });
        
        // Build available categories list
        this.WhenAnyValue(x => x.Actions)
            .Select(actions =>
            {
                var categories = new List<CategoryFilterOption>
                {
                    new(AllCategoryFilter, AllCategoryFilter, false)
                };
                var allCategories = actions
                    .SelectMany(a => a.Categories ?? Enumerable.Empty<string>())
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .Distinct()
                    .OrderBy(c => c);
                categories.AddRange(allCategories.Select(category =>
                    new CategoryFilterOption(category, category, false)));
                if (actions.Any(a => a.Categories == null || a.Categories.Count == 0))
                {
                    categories.Add(new CategoryFilterOption("(No Category)", "(No Category)", false));
                }

                foreach (var category in categories)
                {
                    category.UpdateState(SelectedCategoryFilter);
                }

                return categories.AsEnumerable();
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.AvailableCategories, out _availableCategories);
        
        this.WhenAnyValue(x => x.ActionFilter, x => x.SelectedCategoryFilter, x => x.Actions, x => x.FavoriteActionsRevision, x => x.RecentActionsRevision)
            .Throttle(TimeSpan.FromMilliseconds(200))
            .DistinctUntilChanged()
            .Select((tuple, cancellationToken) =>
            {
                var (textFilter, categoryFilter, actions, _, _) = tuple;
                Dictionary<(string SourceName, string ActionName, string ParameterSet), DateTime>? recentActions = null;
                
                // Apply category filter first
                IEnumerable<ScriptConfig> configs = actions;
                if (categoryFilter == FavoritesCategoryFilter)
                {
                    configs = configs.Where(action => action.PredefinedArgumentSets.Any(preset => IsPresetFavorite(action.FullName, preset.Description)));
                }
                else if (categoryFilter == RecentCategoryFilter)
                {
                    recentActions = (AppSettingsService.Load().Recent?.Values ?? Enumerable.Empty<RecentAction>())
                        .GroupBy(recent => (
                            recent.ActionId.SourceName,
                            recent.ActionId.ActionName,
                            recent.ActionId.ParameterSet))
                        .ToDictionary(group => group.Key, group => group.Max(recent => recent.Timestamp));

                    configs = configs.Where(action => recentActions.Keys.Any(recent =>
                        recent.SourceName == (action.SourceName ?? string.Empty) && recent.ActionName == action.Name));
                }
                else if (!string.IsNullOrWhiteSpace(categoryFilter) && categoryFilter != AllCategoryFilter)
                {
                    if (categoryFilter == "(No Category)")
                    {
                        configs = configs.Where(x => x.Categories == null || x.Categories.Count == 0);
                    }
                    else
                    {
                        configs = configs.Where(x => x.Categories != null && x.Categories.Contains(categoryFilter));
                    }
                }

                // Create flat list without duplicates - each action appears only once
                // Determine the tag to use: use the category filter if set, otherwise use first category or "(No Category)"
                var expandedEntries = configs.SelectMany(c =>
                {
                    // Determine the tag for this action
                    string tag;
                    if (!string.IsNullOrWhiteSpace(categoryFilter) &&
                        categoryFilter != AllCategoryFilter &&
                        categoryFilter != FavoritesCategoryFilter &&
                        categoryFilter != RecentCategoryFilter)
                    {
                        tag = categoryFilter;
                    }
                    else if (c.Categories != null && c.Categories.Count > 0)
                    {
                        tag = c.Categories[0]; // Use first category only
                    }
                    else
                    {
                        tag = "(No Category)";
                    }
                    
                    // Expand to include all predefined argument sets
                    return c.PredefinedArgumentSets.Select(p => new TaggedScriptConfig(
                        tag,
                        p.Description == "<default>" ? c.Name : $"{c.Name} - {p.Description}",
                        c,
                        p,
                        IsPresetFavorite(c.FullName, p.Description)
                    )).Where(entry => categoryFilter != FavoritesCategoryFilter || entry.IsFavorite);
                });
                
                // Apply text filter to expanded entries
                if (!string.IsNullOrWhiteSpace(textFilter))
                {
                    expandedEntries = expandedEntries.Where(x => x.Name.Contains(textFilter, StringComparison.InvariantCultureIgnoreCase));
                }

                if (recentActions != null)
                {
                    expandedEntries = expandedEntries
                        .Where(entry => recentActions.ContainsKey((
                            entry.Config.SourceName ?? string.Empty,
                            entry.Config.Name,
                            entry.ArgumentSet?.Description ?? "<default>")))
                        .OrderByDescending(entry => recentActions[(
                            entry.Config.SourceName ?? string.Empty,
                            entry.Config.Name,
                            entry.ArgumentSet?.Description ?? "<default>")]);
                }
                else
                {
                    expandedEntries = expandedEntries.OrderBy(x => x.Name);
                }
                
                return expandedEntries;
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.FilteredActionList, out _filteredActionList);

        // Base action count (unique ScriptConfig items)
        this.WhenAnyValue(x => x.Actions)
            .Select(list => list?.Count ?? 0)
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.BaseActionCount, out _baseActionCount);
        
        // Filtered base action count (unique ScriptConfig items in filtered list)
        this.WhenAnyValue(x => x.FilteredActionList)
            .Select(list => 
            {
                if (list == null) return 0;
                // Count unique ScriptConfig items
                return list.Select(x => x.Config).Distinct().Count();
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.FilteredBaseActionCount, out _filteredBaseActionCount);
        
        // Base action count display text
        this.WhenAnyValue(x => x.FilteredBaseActionCount, x => x.BaseActionCount, x => x.ActionFilter, x => x.SelectedCategoryFilter)
            .Select(tuple =>
            {
                var (filteredCount, totalCount, textFilter, categoryFilter) = tuple;
                
                // Check if any filtering is applied
                bool isFiltering = !string.IsNullOrWhiteSpace(textFilter) || 
                                  (!string.IsNullOrWhiteSpace(categoryFilter) && categoryFilter != "All");
                
                if (isFiltering)
                {
                    return $"Actions: {filteredCount}/{totalCount}";
                }
                else
                {
                    return $"Actions: {totalCount}";
                }
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.BaseActionCountText, out _baseActionCountText);

        // Parameter set count (count of argument sets with non-default descriptions)
        this.WhenAnyValue(x => x.Actions)
            .Select(list => 
            {
                if (list == null) return 0;
                // Count all argument sets that have Description != "<default>"
                return list.Sum(action => 
                    action.PredefinedArgumentSets?.Count(argSet => argSet.Description != "<default>") ?? 0);
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.ParameterSetCount, out _parameterSetCount);
        
        // Filtered parameter set count (count of filtered argument sets with non-default descriptions)
        this.WhenAnyValue(x => x.FilteredActionList)
            .Select(list => 
            {
                if (list == null) return 0;
                // Count argument sets from filtered actions where Description != "<default>"
                return list.Count(tagged => tagged.ArgumentSet?.Description != "<default>");
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.FilteredParameterSetCount, out _filteredParameterSetCount);
        
        // Parameter set count display text
        this.WhenAnyValue(x => x.FilteredParameterSetCount, x => x.ParameterSetCount, x => x.ActionFilter, x => x.SelectedCategoryFilter)
            .Select(tuple =>
            {
                var (filteredCount, totalCount, textFilter, categoryFilter) = tuple;
                
                // Check if any filtering is applied
                bool isFiltering = !string.IsNullOrWhiteSpace(textFilter) || 
                                  (!string.IsNullOrWhiteSpace(categoryFilter) && categoryFilter != "All");
                
                if (isFiltering)
                {
                    return $"Presets: {filteredCount}/{totalCount}";
                }
                else
                {
                    return $"Presets: {totalCount}";
                }
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.ParameterSetCountText, out _parameterSetCountText);
            
        Observable
            .FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                h => this.ExecutionLog.CollectionChanged += h,
                h => this.ExecutionLog.CollectionChanged -= h)
            .Throttle(TimeSpan.FromMilliseconds(500))
            .Select(_ => Unit.Default) // We don't care about the event args; we just want to know something changed.
            .StartWith(Unit.Default) // To ensure initial population.
            .CombineLatest(
                this.WhenAnyValue(
                    x => x.SelectedAction, 
                    x=>x.CompactedHistoryForCurrent,
                    x=>x.TermForCurrentHistoryFilter
                    ).Where(x => x.Item1 != null).Throttle(TimeSpan.FromMilliseconds(200)),
                (_, selectedAction) => selectedAction)
            .Select(data =>
            {
                var (selectedAction, compacted, term) = data;
                var filtered = this.ExecutionLog.Where(y => y.Source == selectedAction!.SourceName && y.Name == selectedAction.Name);
                
                if (compacted)
                {
                    filtered = filtered.GroupBy(x => x.ParametersDescriptionString(), (key, group) => group.First());
                }

                if (string.IsNullOrWhiteSpace(term) == false)
                {
                    filtered = filtered.Where(x => x.Parameters.Values.Any(p => p?.Contains(term, StringComparison.InvariantCultureIgnoreCase) == true));
                }

                return filtered;
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.ExecutionLogForCurrent, out _executionLogForCurrent);

        // Create grouped execution log with date dividers
        Observable
            .FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                h => this.ExecutionLog.CollectionChanged += h,
                h => this.ExecutionLog.CollectionChanged -= h)
            .Throttle(TimeSpan.FromMilliseconds(500))
            .Select(_ => Unit.Default)
            .StartWith(Unit.Default)
            .Select(_ =>
            {
                var items = new List<ExecutionLogItemBase>();
                DateTime? lastDate = null;
                
                foreach (var action in ExecutionLog)
                {
                    var actionDate = action.Timestamp.Date;
                    
                    // Add date header if the date changed
                    if (lastDate == null || lastDate != actionDate)
                    {
                        items.Add(new ExecutionLogDateHeader(actionDate));
                        lastDate = actionDate;
                    }
                    
                    items.Add(new ExecutionLogItemAction(action));
                }
                
                return items.AsEnumerable();
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.ExecutionLogGrouped, out _executionLogGrouped);

        // Create available dates list for date picker
        Observable
            .FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                h => this.ExecutionLog.CollectionChanged += h,
                h => this.ExecutionLog.CollectionChanged -= h)
            .Throttle(TimeSpan.FromMilliseconds(500))
            .Select(_ => Unit.Default)
            .StartWith(Unit.Default)
            .Select(_ =>
            {
                // Group by date and count items
                var dateGroups = ExecutionLog
                    .GroupBy(x => x.Timestamp.Date)
                    .OrderByDescending(g => g.Key)
                    .Select(g => new DateGroupInfo(g.Key, g.Count()))
                    .ToList();
                
                return dateGroups.AsEnumerable();
            })
            .ObserveOn(RxApp.MainThreadScheduler)
            .ToProperty(this, x => x.AvailableDates, out _availableDates);

        this.WhenAnyValue(x => x.SelectedAction)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(s =>
            {
                TermForCurrentHistoryFilter = "";
            });

        
        _appUpdateScheduler = new RealTimeScheduler(TimeSpan.FromDays(1), TimeSpan.FromHours(1), async () =>
        {
            await RefreshInfoAbouAppUpdates();
        });
        _appUpdateScheduler.Run();

        _outdatedRepoCheckingScheduler = new RealTimeScheduler(TimeSpan.FromHours(4), TimeSpan.FromHours(1), async () =>
        {
            await RefreshInfoAboutRepositories();
        });

        _outdatedRepoCheckingScheduler.Run();


        ActionParametersPanel = new ObservableCollection<Panel>();
        BuildUi();
    }

    private bool _compactedHistoryForCurrent;

    public bool CompactedHistoryForCurrent
    {
        get => _compactedHistoryForCurrent;
        set => this.RaiseAndSetIfChanged(ref _compactedHistoryForCurrent, value);
    }

    private string _termForCurrentHistoryFilter;

    public string TermForCurrentHistoryFilter
    {
        get => _termForCurrentHistoryFilter;
        set => this.RaiseAndSetIfChanged(ref _termForCurrentHistoryFilter, value);
    }
    
    
    private async Task RefreshInfoAbouAppUpdates()
    {
        IsRefreshingAppUpdates = true;
        try
        {
            var isNewerVersion = await appUpdater.CheckIsNewerVersionAvailable();
            if (isNewerVersion)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    ShowNewVersionAvailable = true;
                });
            }
        }
        finally
        {
            IsRefreshingAppUpdates = false;
        }
    }

    private async Task RefreshInfoAboutRepositories()
    {
        IsRefreshingRepositories = true;
        try
        {
            var outOfDateRepos = await _configRepositoryUpdater.CheckAllRepositories();
            Dispatcher.UIThread.Post(() =>
            {
                OutOfDateConfigRepositories.Clear();
                OutOfDateConfigRepositories.AddRange(outOfDateRepos);
            });
        }
        finally
        {
            IsRefreshingRepositories = false;
        }
    }

    public void CheckForUpdates()
    {
        appUpdater.OpenLatestReleaseLog();
        
    }

    private bool _isInstallingUpdate;

    public bool IsInstallingUpdate
    {
        get => _isInstallingUpdate;
        private set => this.RaiseAndSetIfChanged(ref _isInstallingUpdate, value);
    }

    public async Task InstallUpdate()
    {
        if (IsInstallingUpdate)
        {
            return;
        }

        IsInstallingUpdate = true;
        try
        {
            await appUpdater.InstallLatestVersionAsync();
        }
        finally
        {
            IsInstallingUpdate = false;
        }
    }

    public void DismissNewVersionAvailable()
    {
        ShowNewVersionAvailable = false;
    }

    public void DismissOutdatedRepositories()
    {
        OutOfDateConfigRepositories.Clear();
    }
    private IEnumerable<IControlRecord> _controlRecords;
    private Dictionary<string, Avalonia.Controls.Border> _parameterContainers = new();
    private Dictionary<string, Avalonia.Controls.TabItem> _parameterGroupTabs = new(StringComparer.OrdinalIgnoreCase);

    //private ActionsConfig config;
    
    private ScriptConfig _selectedAction;
    private ArgumentSet _selectedArgumentSet;

    private void BuildUi()
    {
        IsLoadingConfig = true;
        Task.Run(() =>
        {
            var selectedActionName = SelectedAction?.Name;
            var appSettings = AppSettingsService.Load();
            var sources = appSettings.ConfigScripts == null || appSettings.ConfigScripts.Count == 0
                ? SampleScripts
                : appSettings.ConfigScripts;
            var actions = new List<ScriptConfig>();
            var allCorruptedFiles = new List<string>();

            var results = sources.Select(source => ScriptConfigReader.LoadWithErrorTracking(source, appSettings)).ToList();
            var el = AppSettingsService.LoadExecutionLog();
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var result in results)
                {
            
                    actions.AddRange(result.Configs.OrderBy(x => x.SourceName).ThenBy(x => x.Name));
                    allCorruptedFiles.AddRange(result.CorruptedFiles);
                }


                foreach (var action in actions)
                {
                    var withMarkers = action.Params.Aggregate
                    (
                        seed: action.Command,
                        func: (string accumulate, ScriptParam source) =>
                            accumulate.Replace("{" + source.Name + "}", "[!@#]{" + source.Name + "}[!@#]")
                    );

                    action.CommandFormatted.AddRange(withMarkers.Split("[!@#]").Select(x =>
                    {
                        var inline = new Run(x);
                        if (x.StartsWith("{"))
                        {

                            inline.Foreground = ParameterBrush;
                        }

                        return inline;
                    }));

                    // Format InstallCommand if it exists
                    if (!string.IsNullOrWhiteSpace(action.InstallCommand))
                    {
                        var installWithMarkers = action.Params.Aggregate
                        (
                            seed: action.InstallCommand,
                            func: (string accumulate, ScriptParam source) =>
                                accumulate.Replace("{" + source.Name + "}", "[!@#]{" + source.Name + "}[!@#]")
                        );

                        action.InstallCommandFormatted.AddRange(installWithMarkers.Split("[!@#]").Select(x =>
                        {
                            var inline = new Run(x);
                            if (x.StartsWith("{"))
                            {
                                inline.Foreground = ParameterBrush;
                            }

                            return inline;
                        }));
                    }
                }
                
                Actions = actions;

                ActionsReloaded?.Invoke(this, EventArgs.Empty);

                if (string.IsNullOrWhiteSpace(selectedActionName) == false && Actions.FirstOrDefault(x => x.Name == selectedActionName) is { } previouslySelected)
                {
                    SelectedAction = previouslySelected;
                }
                ExecutionLog.Clear();
            
                ExecutionLog.AddRange(el);
                IsLoadingConfig = false;
                if (allCorruptedFiles.Count > 0)
                {
                    ShowCorruptedFilesDialog(allCorruptedFiles);
                }
            });
        });
    }
    
    private async void ShowCorruptedFilesDialog(List<string> corruptedFiles)
    {
        var fileList = string.Join("\n", corruptedFiles.Select(f => $"• {f}"));
        var message = $"The following configuration files are corrupted and were skipped:\n\n{fileList}\n\nPlease check these files for JSON syntax errors.";
        var messageBox = MessageBoxManager.GetMessageBoxStandard(
            "Corrupted Configuration Files", 
            message, 
            icon: MsBox.Avalonia.Enums.Icon.Warning,
            windowStartupLocation: WindowStartupLocation.CenterOwner);
        
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            await messageBox.ShowWindowDialogAsync(desktop.MainWindow);
        }
    }
    
    private static List<ConfigScriptEntry> SampleScripts => new()
    {
        new ConfigScriptEntry
        {
            Name = "Samples",
            Path = Path.Combine(AppContext.BaseDirectory,"Scripts/TextInputScript.json"),
            Type = ConfigScriptType.File
        }
    };

    public ArgumentSet? SelectedArgumentSet
    {
        get => _selectedArgumentSet;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedArgumentSet, value);
            RaisePresetFavoriteChanged();
            if (SelectedAction is { } selectedAction && _selectedArgumentSet is { Arguments: {}  arguments, Description: var setName})
            {
                Dictionary<string, PasswordBoxState>? preservedPasswordStates = null;
                if (setName == DefaultParameterSetName)
                {
                    if (AppSettingsService.TryGetDefaultOverrides(selectedAction.Name, selectedAction.SourceName) is { } overrides)
                    {
                        arguments = new Dictionary<string, string>(arguments);
                        foreach (var (argName, argValue) in overrides)
                        {
                            arguments[argName] = argValue;
                        }
                    }
                }

                // Handle fallbackToExisting: preserve current values when new set has empty values
                if (_selectedArgumentSet.FallbackToExisting && _controlRecords != null)
                {
                    var currentPasswordStates = CapturePasswordStates();
                    // Harvest current parameter values from UI controls
                    var currentValues = new Dictionary<string, string>();
                    foreach (var controlRecord in _controlRecords)
                    {
                        var controlValue = controlRecord is PasswordControl { Control: PasswordBox passwordBox }
                            ? string.IsNullOrWhiteSpace(passwordBox.VaultKey)
                                ? passwordBox.Password
                                : VaultReference.Format(passwordBox.VaultKey)
                            : controlRecord.GetFormattedValue()?.Trim();
                        if (!string.IsNullOrEmpty(controlValue))
                        {
                            currentValues[controlRecord.Name] = controlValue;
                        }
                    }

                    // Merge: use new set's values if non-empty, otherwise preserve current values
                    arguments = new Dictionary<string, string>(arguments);
                    foreach (var param in selectedAction.Params)
                    {
                        // If the new set doesn't have this parameter or has an empty value
                        if ((!arguments.ContainsKey(param.Name) || string.IsNullOrEmpty(arguments[param.Name])) 
                            && currentValues.ContainsKey(param.Name))
                        {
                            // Preserve the current value
                            arguments[param.Name] = currentValues[param.Name];
                            if (param.Prompt == PromptType.Password &&
                                currentPasswordStates.TryGetValue(param.Name, out var passwordState))
                            {
                                preservedPasswordStates ??= new Dictionary<string, PasswordBoxState>(
                                    StringComparer.OrdinalIgnoreCase);
                                preservedPasswordStates[param.Name] = passwordState;
                            }
                        }
                    }
                }

                RenderParameterForm(selectedAction, arguments, setName);
                if (preservedPasswordStates is not null)
                {
                    RestorePasswordStates(preservedPasswordStates);
                }
            }
        }
    }


    private void RenderParameterForm(ScriptConfig action, Dictionary<string, string> parameterValues, string? parameterSetName = null)
    {
        ActionParametersPanel.Clear();


        // Action panel could be used by creating custom user control with Description, description etc.
        // Just ParamsPanel should be generated dynamically
        //var actionPanel = new StackPanel();

        // Create IPanel with controls for all parameters
        var paramsPanel = _paramsPanelFactory.Create(action, parameterValues,  (title, command) =>
        {
            if (SelectedAction != null)
            {
                var taskCompletionSource = new TaskCompletionSource<string?>();
                try
                {
                    var started = ExecuteCommand(command, this.SelectedAction, useSystemShell:false, title, s =>
                    {
                        taskCompletionSource.SetResult(s);
                    });
                    if (!started)
                    {
                        taskCompletionSource.TrySetResult(null);
                    }
                }
                catch (Exception e)
                {
                    taskCompletionSource.SetException(e);
                }
                return taskCompletionSource.Task;
            }

            return Task.FromResult("");
        }, parameterSetName);

        // Add panel with param controls to action panel
        //actionPanel.Children.Add(paramsPanel.Panel);

        // Add action panel to root container with all action panels
        ActionParametersPanel.Add(paramsPanel.Panel);

        // Write down param controls to read easier later - TODO: figure out better way, support multiple actions
        _controlRecords = paramsPanel.ControlRecords;
        _parameterContainers = paramsPanel.ParameterContainers;
        _parameterGroupTabs = paramsPanel.ParameterGroupTabs;

        // Clear any pending MCP approval when the action changes
        CancelMcpApproval();
    }

    private int jobCounter;
    private RunningJobViewModel _selectedRunningJob;
    private bool _selectedActionInstalled;
    private readonly GithubUpdater appUpdater;
    private readonly RealTimeScheduler _appUpdateScheduler;
    private readonly RealTimeScheduler _outdatedRepoCheckingScheduler;
    private List<ScriptConfig> _actions = new ();

    public void ResetDefaults()
    {
        if (SelectedAction is not null)
        {
            try
            {
                AppSettingsService.UpdateDefaultOverrides(new ActionDefaultOverrides
                {
                    ActionName = SelectedAction.Name,
                    SourceName = SelectedAction.SourceName,
                    Defaults = new Dictionary<string, string>()
                });
            }
            catch (Exception exception)
            {
                ShowParameterPersistenceError("Defaults were not reset", exception);
                return;
            }
            BuildUi();
        }
    }
    public void InstallScript()
    {
        if (SelectedAction is { InstallCommand: {} installCommand } selectedAction )
        {
            if (selectedAction.RunInstallCommandAsAdmin && IsAdministrator() == false)
            {
                NotifyAboutMissingAdminRights();
                return;
            }

            ExecuteCommand(
                installCommand,
                selectedAction,
                useSystemShell: false,
                title: $"Install {selectedAction.Name}",
                isInstallCommand: true,
                validateRequiredParameters: true);
        }
    }

    private static void NotifyAboutMissingAdminRights()
    {
        var messageBoxStandardWindow = MessageBoxManager.GetMessageBoxStandard("Missing permissions", "This scripts requires administrator rights.\r\n\r\nPlease restart the app as administrator. ", icon: MsBox.Avalonia.Enums.Icon.Forbidden);
        messageBoxStandardWindow.ShowAsync();
    }

    public static bool IsAdministrator()
    {
        if (OperatingSystem.IsWindows())
        {
            var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }

        return true;
    }

    public void OpenSettingsWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime {MainWindow: {} mainWindow})
        {
            var window = new SettingsWindow();
            window.Closed += (sender, args) =>
            {
                RefreshSettings();
            };
            window.Show(mainWindow);
        }
    }

    public void OpenMcpConfigWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime {MainWindow: {} mainWindow})
        {
            var window = new McpConfigWindow();
            window.Show(mainWindow);
        }
    }

    public void OpenSelectedActionMcpConfigWindow()
    {
        if (SelectedAction is not { } selectedAction)
            return;

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime {MainWindow: {} mainWindow})
        {
            var window = new McpConfigWindow(selectedAction.FullName);
            window.Show(mainWindow);
        }
    }

    /// <summary>
    /// Fired after actions are reloaded so the MCP host can refresh its tool list.
    /// </summary>
    public event EventHandler? ActionsReloaded;

    /// <summary>
    /// Apply parameter values coming from an MCP tool call into the currently rendered form controls.
    /// Must be called on the UI thread after RenderParameterForm has run.
    /// </summary>
    public void ApplyMcpParameterValues(
        IReadOnlyDictionary<string, string> args,
        IReadOnlySet<string> explicitKeys,
        bool highlightExplicitValues)
    {
        foreach (var controlRecord in _controlRecords)
        {
            if (args.TryGetValue(controlRecord.Name, out var value))
            {
                // The form already contains configured and preset defaults. Reapplying an
                // implicit password default can detach a remembered vault binding, so passwords
                // are changed only when the MCP caller explicitly supplied them.
                if (controlRecord is PasswordControl && !explicitKeys.Contains(controlRecord.Name))
                {
                    continue;
                }

                controlRecord.SetValueFromString(value);
            }
        }
        if (highlightExplicitValues)
        {
            HighlightMcpRows(explicitKeys);
        }
    }

    // ── MCP approval state ───────────────────────────────────────────────────

    private bool _isAwaitingMcpApproval;
    public bool IsAwaitingMcpApproval
    {
        get => _isAwaitingMcpApproval;
        private set => this.RaiseAndSetIfChanged(ref _isAwaitingMcpApproval, value);
    }

    private Action? _onMcpAccept;
    private Action? _onMcpReject;

    /// <summary>
    /// Called by McpUiBridge when an MCP call requires approval.
    /// Puts the UI into approval state: shows Accept/Reject buttons, highlights MCP rows.
    /// Also brings the main window to the foreground so the user notices the pending confirmation.
    /// </summary>
    public void BeginMcpApproval(Action onAccept, Action onReject)
    {
        _onMcpAccept = onAccept;
        _onMcpReject = onReject;
        IsAwaitingMcpApproval = true;

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } mainWindow })
        {
            mainWindow.WindowState = Avalonia.Controls.WindowState.Normal;
            mainWindow.Activate();
        }
    }

    /// <summary>Invoked by the Accept button — runs the script and clears approval state.</summary>
    public void AcceptMcpRun()
    {
        var accept = _onMcpAccept;
        ClearApprovalCallbacks();
        accept?.Invoke();
    }

    /// <summary>Invoked by the Reject button — cancels the MCP call and clears approval state.</summary>
    public void RejectMcpRun()
    {
        var reject = _onMcpReject;
        ClearApprovalCallbacks();
        reject?.Invoke();
    }

    /// <summary>
    /// Called on action switch or CancellationToken cancellation to tear down any pending approval
    /// without invoking callbacks (the tcs is already being resolved by the ct path).
    /// </summary>
    public void CancelMcpApproval()
    {
        ClearApprovalCallbacks();
    }

    private void ClearApprovalCallbacks()
    {
        _onMcpAccept = null;
        _onMcpReject = null;
        IsAwaitingMcpApproval = false;
        ClearMcpHighlight();
    }

    // ── Parameter row highlighting ────────────────────────────────────────────

    private void HighlightMcpRows(IEnumerable<string> paramNames)
    {
        var names = new HashSet<string>(paramNames, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, border) in _parameterContainers)
        {
            if (names.Contains(name))
                border.Classes.Add("mcpModified");
            else
                border.Classes.Remove("mcpModified");
        }

        foreach (var tab in _parameterGroupTabs.Values.Distinct())
            tab.Classes.Remove("mcpModified");

        var modifiedTabs = names
            .Select(name => _parameterGroupTabs.TryGetValue(name, out var tab) ? tab : null)
            .Where(tab => tab != null)
            .Distinct();
        foreach (var tab in modifiedTabs)
            tab!.Classes.Add("mcpModified");
    }

    private void ClearMcpHighlight()
    {
        foreach (var border in _parameterContainers.Values)
            border.Classes.Remove("mcpModified");

        foreach (var tab in _parameterGroupTabs.Values.Distinct())
            tab.Classes.Remove("mcpModified");
    }

    public void ForceRefresh()
    {
        Task.Run(async () =>
        {
            await RefreshInfoAbouAppUpdates();
        });
        Task.Run(async () =>
        {
            await RefreshInfoAboutRepositories();
        });
        BuildUi();
    }
    public void RefreshSettings() => BuildUi();

    public void OpenVaultWindow() => TryToOpenDialog<Vault>();

    public void TryToOpenDialog<T>(Action? callback = null) where T : Window, new()
    {
        var window = new T();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime {MainWindow: {} mainWindow})
        {
            window.ShowDialog(mainWindow);
            callback?.Invoke();
        }
    }

    public async void PullRepoChanges(object arg)
    {
        if (arg is OutdatedRepositoryModel record)
        {
            record.IsPulling = true;
            var pulledWithSuccess = false;
            IReadOnlyList<string> releaseNotes = Array.Empty<string>();
            try
            {
                await Task.Run(async () => (pulledWithSuccess,releaseNotes) = await _configRepositoryUpdater.RefreshRepository(record.Path));
            }
            finally
            {
                record.IsPulling = false;
                if (pulledWithSuccess)
                {

                    OutOfDateConfigRepositories.Remove(record);
                    RefreshSettings();
                    var changesWindow = new RepositoryChangesWindow(releaseNotes);
                    if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
                    {
                        await changesWindow.ShowDialog(owner);
                    }
                    else
                    {
                        changesWindow.Show();
                    }
                }
            }
            
        }
    }

    public bool SelectedActionInstalled
    {
        get => _selectedActionInstalled;
        set => this.RaiseAndSetIfChanged(ref _selectedActionInstalled, value);
    }

    public static (string commandPath, string args) SplitCommandAndArgs(string command)
    {
        var parts = SplitCommand(command);
        return (parts.Length > 0 ? parts[0] : "", parts.Length > 1 ? parts[1] : "");
    }

    public const string VaultReferencePrefix = VaultReference.Prefix;
    public const string DefaultParameterSetName = "<default>";

    public void SaveAsDefault()
    {
        if (SelectedAction == null)
        {
            return;
        }

        Dictionary<string, string> defaultOverrides;
        try
        {
            defaultOverrides = HarvestCurrentParameters(
                passwordPersistenceScope: "default");
        }
        catch (Exception exception)
        {
            ShowParameterPersistenceError("Defaults were not saved", exception);
            return;
        }
        try
        {
            AppSettingsService.UpdateDefaultOverrides(new ActionDefaultOverrides
            {
                ActionName = SelectedAction.Name,
                SourceName = SelectedAction.SourceName,
                Defaults = defaultOverrides
            });
        }
        catch (Exception exception)
        {
            ShowParameterPersistenceError("Defaults were not saved", exception);
            return;
        }
        BuildUi();
    }

    public async void CopyParametersSetup()
    {
        var clipboard = GetClipboard();
        if (clipboard is null)
        {
            return;
        }

        var setup = HarvestCurrentParameters(passwordPersistenceScope: null, includePasswords: false);
        var serialized = JsonSerializer.Serialize(setup, new JsonSerializerOptions()
        {
            WriteIndented = true
        });

        await clipboard.SetTextAsync(serialized);

    }

    private IClipboard? GetClipboard()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
            { MainWindow: { } mainWindow })
        {
            return mainWindow.Clipboard;
        }

        return null;
    }
    
    public async void PasteParametersSetup()
    {
        var clipboard = GetClipboard();
        if (clipboard is null || SelectedAction is not { } selectedAction)
        {
            return;
        }

        var payload = await clipboard.TryGetTextAsync();
        if (payload is not null &&
            payload.IndexOf('{') is { } first &&
            payload.LastIndexOf('}') is { } last &&
            first > -1 && last > first)
        {
            try
            {
                var actualPayload = payload.Substring(first, (last+1) - first);
                //INFO: When you send JSON via MSTeams, you will get extra non-breaking spaces on the other side. Those extra white-spaces breaks deserializer
                actualPayload = actualPayload.Replace(" "+ (char)160, " ");
                var data = JsonSerializer.Deserialize<Dictionary<string, string>>(actualPayload)
                           ?? throw new JsonException("The parameter setup is empty.");
                var passwordStates = CapturePasswordStates();

                foreach (var param in selectedAction.Params)
                {
                    if (param.Prompt == PromptType.Password && passwordStates.TryGetValue(param.Name, out var state))
                    {
                        // Clipboard setup intentionally excludes passwords. Keep enough serialized
                        // state for rendering, then restore the exact control state below so an
                        // opaque manual value that resembles a Vault reference stays manual.
                        data[param.Name] = string.IsNullOrWhiteSpace(state.VaultKey)
                            ? string.Empty
                            : VaultReference.Format(state.VaultKey);
                    }
                }

                RenderParameterForm(selectedAction, data);
                RestorePasswordStates(passwordStates);
            }
            catch (InvalidOperationException exception)
            {
                ShowParameterPersistenceError("Parameters were not pasted", exception);
            }
            catch
            {
                var messageBoxStandardWindow = MessageBoxManager.GetMessageBoxStandard("Incorrect data", "Clipboard content is not valid JSON with parameter set", icon: MsBox.Avalonia.Enums.Icon.Error);
                await messageBoxStandardWindow.ShowAsync();
            }
        }
        else
        {
            var messageBoxStandardWindow = MessageBoxManager.GetMessageBoxStandard("Incorrect data", "Clipboard content is not JSON", icon:  MsBox.Avalonia.Enums.Icon.Error);
            await messageBoxStandardWindow.ShowAsync();
        }
    }

    private Dictionary<string, PasswordBoxState> CapturePasswordStates() => _controlRecords
        .OfType<PasswordControl>()
        .ToDictionary(
            control => control.Name,
            control => ((PasswordBox)control.Control).CaptureState(),
            StringComparer.OrdinalIgnoreCase);

    private void RestorePasswordStates(IReadOnlyDictionary<string, PasswordBoxState> states)
    {
        foreach (var control in _controlRecords.OfType<PasswordControl>())
        {
            if (states.TryGetValue(control.Name, out var state))
            {
                ((PasswordBox)control.Control).RestoreState(state);
            }
        }
    }

    private Dictionary<string, string> HarvestCurrentParameters(
        string? passwordPersistenceScope,
        bool includePasswords = true)
    {
        var defaultOverrides = new Dictionary<string, string>();
        List<VaultEntry>? vaultEntries = null;
        var vaultChanged = false;
        foreach (var controlRecord in _controlRecords)
        {
            if (controlRecord is PasswordControl {Control: PasswordBox passwordBox})
            {
                if (includePasswords == false)
                {
                    continue;
                }

                if (passwordBox.HasInvalidVaultReference)
                {
                    throw new InvalidOperationException(
                        $"Password parameter '{controlRecord.Name}' contains an invalid Vault reference.");
                }

                if (string.IsNullOrWhiteSpace(passwordBox.VaultKey) == false)
                {
                    defaultOverrides[controlRecord.Name] = VaultReference.Format(passwordBox.VaultKey);
                }
                else
                {
                    if (passwordPersistenceScope is null)
                    {
                        defaultOverrides[controlRecord.Name] = passwordBox.Password ?? string.Empty;
                        continue;
                    }

                    vaultEntries ??= _vaultProvider.ReadFromVault().ToList();
                    var vaultKeyName = HiddenVaultKey.Create(
                        SelectedAction?.SourceName,
                        SelectedAction?.Name ?? throw new InvalidOperationException("No action is selected."),
                        passwordPersistenceScope,
                        controlRecord.Name);
                    vaultEntries.RemoveAll(entry =>
                        string.Equals(entry.Name, vaultKeyName, StringComparison.Ordinal));

                    vaultEntries.Add(new VaultEntry
                    {
                        Name = vaultKeyName,
                        Secret = passwordBox.Password
                    });
                    vaultChanged = true;
                    defaultOverrides[controlRecord.Name] = VaultReference.Format(vaultKeyName);
                }
            }
            else
            {
                var controlValue = controlRecord.GetFormattedValue()?.Trim();
                defaultOverrides[controlRecord.Name] = controlValue ?? string.Empty;
            }
        }

        if (vaultChanged)
        {
            _vaultProvider.UpdateVault(vaultEntries!);
        }

        return defaultOverrides;
    }

    public void SaveAsPredefined(string setName)
    {
        if (SelectedAction == null)
        {
            return;
        }

        Dictionary<string, string> defaultOverrides;
        try
        {
            defaultOverrides = HarvestCurrentParameters(
                passwordPersistenceScope: $"preset:{setName}");
        }
        catch (Exception exception)
        {
            ShowParameterPersistenceError("Preset was not saved", exception);
            return;
        }
        try
        {
            AppSettingsService.UpdateExtraParameterSet(new ActionExtraPredefinedParameterSet
            {
                ActionName = SelectedAction.Name,
                SourceName = SelectedAction.SourceName,
                Description = setName,
                Arguments = defaultOverrides
            });
        }
        catch (Exception exception)
        {
            ShowParameterPersistenceError("Preset was not saved", exception);
            return;
        }

        var newSet = new ArgumentSet()
        {
            Arguments = defaultOverrides,
            Description = setName,
            IsFavorite = IsPresetFavorite(SelectedAction.FullName, setName)
        };
        var existing = SelectedAction.PredefinedArgumentSets.FirstOrDefault(x => x.Description == setName);
        if (existing != null)
        {

            SelectedAction.PredefinedArgumentSets.Replace(existing, newSet);
        }
        else
        {

            SelectedAction.PredefinedArgumentSets.Add(newSet);
            this.RaisePropertyChanged("SelectedAction.PredefinedArgumentSets");
            SelectedArgumentSet = newSet;
        }
        BuildUi();

    }

    private static void ShowParameterPersistenceError(string title, Exception exception)
    {
        var messageBox = MessageBoxManager.GetMessageBoxStandard(
            title,
            exception.Message,
            icon: MsBox.Avalonia.Enums.Icon.Warning,
            windowStartupLocation: WindowStartupLocation.CenterOwner);
        messageBox.ShowAsync();
    }

    public void OpenDirInVsCode()
    {
        if (SelectedAction is {} action)
        {
            var dirName = Path.GetDirectoryName(action.Source);
            Cli.Wrap("code").WithArguments(dirName).ExecuteAsync();
        }
    }
    
    public void OpenDefinitionInVsCode()
    {
        if (SelectedAction is {} action)
        {
            Cli.Wrap("code").WithArguments(action.Source).ExecuteAsync();
        }
    }


    public async void RunScript()
    {
        if (SelectedAction is { } selectedAction)
        {
            var parameterCapture = CaptureExecutionParameters();
            var parameterResolution = parameterCapture.Resolution;
            if (parameterCapture.ErrorMessage is not null ||
                parameterResolution is null ||
                parameterResolution.VaultIssues.Count > 0)
            {
                HighlightValidationFailures(parameterCapture.Resolution?.VaultIssues
                    .Select(issue => issue.ParameterName) ?? Enumerable.Empty<string>());
                await ShowVaultResolutionErrorAsync(selectedAction, parameterCapture);
                return;
            }

            var missingParameters = FindMissingRequiredParameters(parameterResolution.Values);
            HighlightValidationFailures(missingParameters.Select(record => record.Name));
            if (missingParameters.Count > 0)
            {
                await ShowMissingRequiredParametersAsync(selectedAction, missingParameters);
                return;
            }

            if (selectedAction.RunCommandAsAdmin && IsAdministrator() == false)
            {
                NotifyAboutMissingAdminRights();
                return;
            }


            AddExecutionAudit(selectedAction);

            var selectedActionCommand = selectedAction.Command;
            var actionContext = CaptureRunningJobActionContext(selectedAction);
            
            ExecuteCommand(
                selectedActionCommand,
                selectedAction,
                selectedAction.UseSystemShell,
                parameterValues: parameterResolution.Values,
                actionContext: actionContext);

            try
            {
                var usedParams = HarvestCurrentParameters(
                    passwordPersistenceScope: "execution");
                var executionLogAction = new ExecutionLogAction(
                    DateTime.Now,
                    selectedAction.SourceName,
                    selectedAction.Name,
                    usedParams);
                ExecutionLog.Insert(0, executionLogAction);
                AppSettingsService.UpdateExecutionLog(ExecutionLog.ToList());
            }
            catch (Exception exception)
            {
                var messageBox = MessageBoxManager.GetMessageBoxStandard(
                    "Execution history was not saved",
                    $"The script was started, but its execution history could not be saved. {exception.Message}",
                    icon: MsBox.Avalonia.Enums.Icon.Warning,
                    windowStartupLocation: WindowStartupLocation.CenterOwner);
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
                    { MainWindow: { } mainWindow })
                {
                    await messageBox.ShowWindowDialogAsync(mainWindow);
                }
            }
        }
        
    }

    private ExecutionParameterCapture CaptureExecutionParameters(
        IReadOnlySet<string>? passwordParametersToResolve = null)
    {
        var inputs = _controlRecords
            .Select(record =>
            {
                if (record is PasswordControl { Control: PasswordBox passwordBox })
                {
                    var shouldResolve = passwordParametersToResolve is null ||
                                        passwordParametersToResolve.Contains(record.Name);
                    return new ExecutionParameterInput(
                        record.Name,
                        shouldResolve ? passwordBox.Password : null,
                        IsPassword: true,
                        shouldResolve ? passwordBox.VaultKey : null,
                        shouldResolve && passwordBox.HasInvalidVaultReference);
                }

                return new ExecutionParameterInput(
                    record.Name,
                    record.GetFormattedValue(),
                    IsPassword: false,
                    VaultKey: null);
            })
            .ToList();

        IReadOnlyList<VaultEntry> vaultEntries = Array.Empty<VaultEntry>();
        if (inputs.Any(input => !string.IsNullOrWhiteSpace(input.VaultKey)))
        {
            try
            {
                vaultEntries = _vaultProvider.ReadFromVault();
            }
            catch (Exception exception)
            {
                foreach (var control in _controlRecords.OfType<PasswordControl>())
                {
                    var passwordBox = (PasswordBox)control.Control;
                    if (!string.IsNullOrWhiteSpace(passwordBox.VaultKey))
                    {
                        passwordBox.SetVaultValue(passwordBox.VaultKey, null, null);
                    }
                }

                return new ExecutionParameterCapture(
                    null,
                    $"The vault could not be read. {exception.Message}");
            }
        }

        var resolution = ExecutionParameterResolver.Resolve(inputs, vaultEntries);
        foreach (var resolvedParameter in resolution.ResolvedVaultParameters)
        {
            if (_controlRecords.FirstOrDefault(record =>
                    string.Equals(record.Name, resolvedParameter.ParameterName, StringComparison.OrdinalIgnoreCase))
                is PasswordControl { Control: PasswordBox passwordBox })
            {
                passwordBox.SetVaultValue(
                    resolvedParameter.VaultKey,
                    resolvedParameter.Entry.Secret,
                    resolvedParameter.Entry.ExpiresAt);
            }
        }

        // Never leave an old cached secret in a control whose binding is now invalid.
        foreach (var issue in resolution.VaultIssues)
        {
            if (_controlRecords.FirstOrDefault(record =>
                    string.Equals(record.Name, issue.ParameterName, StringComparison.OrdinalIgnoreCase))
                is PasswordControl { Control: PasswordBox passwordBox })
            {
                if (issue.Status == VaultEntryResolutionStatus.InvalidReference)
                {
                    passwordBox.SetInvalidVaultReference(passwordBox.Password);
                }
                else
                {
                    passwordBox.SetVaultValue(issue.VaultKey, null, null);
                }
            }
        }

        return new ExecutionParameterCapture(resolution, null);
    }

    private async Task ShowVaultResolutionErrorAsync(
        ScriptConfig selectedAction,
        ExecutionParameterCapture parameterCapture)
    {
        var message = parameterCapture.ErrorMessage;
        if (message is null && parameterCapture.Resolution is { } resolution)
        {
            var issues = resolution.VaultIssues.Select(issue =>
            {
                var parameter = selectedAction.Params.FirstOrDefault(param =>
                    string.Equals(param.Name, issue.ParameterName, StringComparison.OrdinalIgnoreCase));
                var reason = issue.Status switch
                {
                    VaultEntryResolutionStatus.Duplicate => "duplicate vault key",
                    VaultEntryResolutionStatus.InvalidReference => "invalid vault reference",
                    _ => "entry not found"
                };
                return $"• {parameter?.DisplayLabel ?? issue.ParameterName} (Vault: {issue.VaultKey}; {reason})";
            });
            message = "The following Vault bindings could not be resolved:\n\n" +
                      string.Join("\n", issues);
        }

        var messageBox = MessageBoxManager.GetMessageBoxStandard(
            "Vault secret unavailable",
            message ?? "The vault binding could not be resolved.",
            icon: MsBox.Avalonia.Enums.Icon.Warning,
            windowStartupLocation: WindowStartupLocation.CenterOwner);
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
            { MainWindow: { } mainWindow })
        {
            await messageBox.ShowWindowDialogAsync(mainWindow);
        }
    }

    private sealed record ExecutionParameterCapture(
        ExecutionParameterResolution? Resolution,
        string? ErrorMessage);

    private RunningJobActionContext CaptureRunningJobActionContext(ScriptConfig action)
    {
        var inputValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var passwordInputs = new Dictionary<string, RunningJobPasswordInput>(StringComparer.OrdinalIgnoreCase);

        foreach (var record in _controlRecords)
        {
            if (record is PasswordControl { Control: PasswordBox passwordBox })
            {
                var vaultKey = passwordBox.VaultKey;
                inputValues[record.Name] = string.IsNullOrWhiteSpace(vaultKey)
                    ? passwordBox.Password ?? string.Empty
                    : VaultReference.Format(vaultKey);
                passwordInputs[record.Name] = new RunningJobPasswordInput(
                    string.IsNullOrWhiteSpace(vaultKey) ? passwordBox.Password : null,
                    vaultKey,
                    passwordBox.HasInvalidVaultReference);
            }
            else
            {
                inputValues[record.Name] = record.GetValueForInput() ?? string.Empty;
            }
        }

        return new RunningJobActionContext(
            action.SourceName,
            action.Name,
            inputValues,
            passwordInputs);
    }

    private List<IControlRecord> FindMissingRequiredParameters(
        IReadOnlyDictionary<string, string?> parameterValues,
        IReadOnlySet<string>? parameterNames = null)
    {
        return _controlRecords
            .Where(record =>
                record.Required &&
                (parameterNames is null || parameterNames.Contains(record.Name)) &&
                             (!parameterValues.TryGetValue(record.Name, out var value) ||
                              (record is PasswordControl
                                  ? string.IsNullOrEmpty(value)
                                  : string.IsNullOrWhiteSpace(value))))
            .ToList();
    }

    private static async Task ShowMissingRequiredParametersAsync(
        ScriptConfig selectedAction,
        IReadOnlyCollection<IControlRecord> missingParameters)
    {
        var labels = missingParameters.Select(record =>
        {
            var parameter = selectedAction.Params.FirstOrDefault(param =>
                string.Equals(param.Name, record.Name, StringComparison.OrdinalIgnoreCase));
            return parameter?.DisplayLabel ?? record.Name;
        });
        var message = "Provide values for the following required parameters:\n\n" +
                      string.Join("\n", labels.Select(label => $"• {label}"));
        var messageBox = MessageBoxManager.GetMessageBoxStandard(
            "Missing required parameters",
            message,
            icon: MsBox.Avalonia.Enums.Icon.Warning,
            windowStartupLocation: WindowStartupLocation.CenterOwner);
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
            { MainWindow: { } mainWindow })
        {
            await messageBox.ShowWindowDialogAsync(mainWindow);
        }
    }

    private void HighlightValidationFailures(IEnumerable<string> paramNames)
    {
        var names = new HashSet<string>(paramNames, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, border) in _parameterContainers)
        {
            if (names.Contains(name))
            {
                border.Classes.Add("validationFailed");
            }
            else
            {
                border.Classes.Remove("validationFailed");
            }
        }

        foreach (var tab in _parameterGroupTabs.Values.Distinct())
        {
            tab.Classes.Remove("validationFailed");
        }

        foreach (var tab in names
                     .Select(name => _parameterGroupTabs.TryGetValue(name, out var groupTab) ? groupTab : null)
                     .Where(tab => tab != null)
                     .Distinct())
        {
            tab!.Classes.Add("validationFailed");
        }
    }

    private bool ExecuteCommand(
        string command,
        ScriptConfig selectedAction,
        bool useSystemShell,
        string? title = null,
        Action<string>? onComplete = null,
        IReadOnlyDictionary<string, string?>? parameterValues = null,
        bool isInstallCommand = false,
        bool validateRequiredParameters = false,
        RunningJobActionContext? actionContext = null)
    {
        var referencedParameterNames = CommandTemplateExpander.GetReferencedParameterNames(
            new[] { command }.Concat(
                isInstallCommand
                    ? Enumerable.Empty<string?>()
                    : selectedAction.EnvironmentVariables.Values));

        if (parameterValues is null)
        {
            var parameterCapture = CaptureExecutionParameters(referencedParameterNames);
            var parameterResolution = parameterCapture.Resolution;
            if (parameterCapture.ErrorMessage is not null ||
                parameterResolution is null ||
                parameterResolution.VaultIssues.Count > 0)
            {
                _ = ShowVaultResolutionErrorAsync(selectedAction, parameterCapture);
                return false;
            }

            parameterValues = parameterResolution.Values;
        }

        if (validateRequiredParameters)
        {
            var missingParameters = FindMissingRequiredParameters(
                parameterValues,
                referencedParameterNames);
            HighlightValidationFailures(missingParameters.Select(record => record.Name));
            if (missingParameters.Count > 0)
            {
                _ = ShowMissingRequiredParametersAsync(selectedAction, missingParameters);
                return false;
            }
        }

        var (commandPathTemplate, argsTemplate) = SplitCommandAndArgs(command);
        var envVariables = isInstallCommand
            ? new Dictionary<string, string?>()
            : new Dictionary<string, string?>(selectedAction.EnvironmentVariables);
        
        // Track parameter replacements for formatting with descriptions
        var parameterReplacements = new List<(string paramName, string value, bool masked, string description)>();
        
        var maskedValues = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var controlRecord in _controlRecords)
        {
            parameterValues.TryGetValue(controlRecord.Name, out var controlValue);
            var replacementValue = controlValue ?? string.Empty;
            var displayValue = controlRecord.MaskingRequired ? "*****" : replacementValue;
            maskedValues[controlRecord.Name] = displayValue;
            
            // Find the parameter description from the action's Params
            var paramDescription = selectedAction.Params.FirstOrDefault(p => p.Name == controlRecord.Name)?.Description ?? string.Empty;
            
            parameterReplacements.Add((controlRecord.Name, displayValue, controlRecord.MaskingRequired, paramDescription));

        }

        var commandPath = CommandTemplateExpander.Expand(commandPathTemplate, parameterValues);
        var args = CommandTemplateExpander.Expand(argsTemplate, parameterValues);
        var maskedCommandPath = CommandTemplateExpander.Expand(commandPathTemplate, maskedValues);
        var maskedArgs = CommandTemplateExpander.Expand(argsTemplate, maskedValues);

        foreach (var (key, value) in envVariables.ToList())
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                envVariables[key] = CommandTemplateExpander.Expand(value, parameterValues);
            }
        }

        var executedCommand = $"{maskedCommandPath} {maskedArgs}";
        
        var executedCommandFormatted = FormatParameterValues(
            executedCommand,
            parameterReplacements.Select(parameter => parameter.value));

        var job = new RunningJobViewModel
        {
            Tile = $"#{jobCounter++} {title ?? selectedAction.Name}",
            ExecutedCommand = executedCommand,
            EnvironmentVariables = envVariables,
            ActionContext = actionContext
        };
        job.ExecutedCommandFormatted.AddRange(executedCommandFormatted);
        
        this.RunningJobs.Add(job);
        SelectedRunningJob = job;

        // Track start time for notification
        var startTime = DateTime.Now;
        
        // Subscribe to job completion for notifications
        job.ExecutionCompleted += async (sender, args) => 
        {
            var elapsed = DateTime.Now - startTime;
            if (_notificationService != null)
            {
                await _notificationService.ShowJobCompletedAsync(
                    job.Tile, 
                    job.Status, 
                    elapsed);
            }
        };

        if (onComplete != null)
        {
            job.ExecutionCompleted += (sender, args) => onComplete(job.RawOutput);
        }

        if (isInstallCommand)
        {
            job.ExecutionCompleted += (sender, args) =>
            {
                if (job.Status == RunningJobStatus.Finished && (job.ExitCode ?? 0) == 0)
                {
                    SelectedActionInstalled = true;
                    AppSettingsService.MarkActionAsInstalled(selectedAction.Name);
                }
            };
        }
        
        job.RunJob(
            commandPath,
            args,
            isInstallCommand ? selectedAction.InstallCommandWorkingDirectory : selectedAction.WorkingDirectory,
            isInstallCommand ? Array.Empty<InteractiveInputDescription>() : selectedAction.InteractiveInputs,
            isInstallCommand ? selectedAction.InstallTroubleshooting : selectedAction.Troubleshooting,
            useSystemShell);
        return true;
    }

    public ObservableCollection<ExecutionLogAction> ExecutionLog { get; set; } = new ();
    
    // Grouped execution log with date dividers
    private readonly ObservableAsPropertyHelper<IEnumerable<ExecutionLogItemBase>> _executionLogGrouped;
    public IEnumerable<ExecutionLogItemBase> ExecutionLogGrouped => _executionLogGrouped.Value;
    
    // Available dates for date picker
    private readonly ObservableAsPropertyHelper<IEnumerable<DateGroupInfo>> _availableDates;
    public IEnumerable<DateGroupInfo> AvailableDates => _availableDates.Value;
    
    // Date picker visibility
    private bool _isDatePickerVisible;
    public bool IsDatePickerVisible
    {
        get => _isDatePickerVisible;
        set => this.RaiseAndSetIfChanged(ref _isDatePickerVisible, value);
    }
    
    // Store reference to the ListBox for scrolling
    public Action<DateTime>? ScrollToDateAction { get; set; }
    
    private readonly ObservableAsPropertyHelper<IEnumerable<ExecutionLogAction>>  _executionLogForCurrent;
    public IEnumerable<ExecutionLogAction>  ExecutionLogForCurrent => _executionLogForCurrent.Value;
    


    public ExecutionLogAction SelectedRecentExecution
    {
        get => _selectedRecentExecution;
        set
        {
            if (value is not null)
            {
                OpenRecentExecution(value);
            }
        }
    }

    private ExecutionLogAction _selectedRecentExecution;

    public void OpenRecentExecution(ExecutionLogAction execution)
    {
        this.RaiseAndSetIfChanged(ref _selectedRecentExecution, execution, nameof(SelectedRecentExecution));
        if (Actions.FirstOrDefault(action =>
                action.Name == execution.Name && action.SourceName == execution.Source) is { } selected)
        {
            SelectedAction = selected;
            RenderParameterForm(selected, execution.Parameters);
        }
    }

    public void OpenRunningJobAction(object arg)
    {
        if (arg is not RunningJobViewModel { ActionContext: { } context })
        {
            return;
        }

        var selected = Actions.FirstOrDefault(action =>
            string.Equals(action.Name, context.ActionName, StringComparison.Ordinal) &&
            string.Equals(action.SourceName, context.SourceName, StringComparison.Ordinal));
        if (selected is null)
        {
            return;
        }

        SelectedAction = selected;
        var initialValues = new Dictionary<string, string>(
            context.InputValues,
            StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in selected.Params.Where(parameter => parameter.Prompt == PromptType.FileContent))
        {
            // File-content controls interpret their initial value as a possible path. Their raw
            // editor content is applied through SetValueFromString after construction instead.
            initialValues[parameter.Name] = string.Empty;
        }
        foreach (var (name, passwordInput) in context.PasswordInputs)
        {
            if (string.IsNullOrWhiteSpace(passwordInput.VaultKey))
            {
                // Preserve the explicit manual/bound distinction even when a manual password
                // happens to begin with the Vault reference prefix.
                initialValues[name] = string.Empty;
            }
        }

        RenderParameterForm(
            selected,
            initialValues);

        foreach (var control in _controlRecords)
        {
            if (!context.InputValues.TryGetValue(control.Name, out var value))
            {
                continue;
            }

            if (control is PasswordControl { Control: PasswordBox passwordBox } &&
                context.PasswordInputs.TryGetValue(control.Name, out var passwordInput))
            {
                if (string.IsNullOrWhiteSpace(passwordInput.VaultKey))
                {
                    if (passwordInput.HasInvalidVaultReference)
                    {
                        passwordBox.SetInvalidVaultReference(passwordInput.ManualValue);
                    }
                    else
                    {
                        passwordBox.SetManualValue(passwordInput.ManualValue);
                    }
                }

                // A Vault-bound password was restored from its reference while rendering. Do not
                // replace it with a secret cached by the old run.
                continue;
            }

            control.SetValueFromString(value);
        }

        IsStatisticsVisible = false;
        IsScriptListVisible = true;
    }
    
    public ExecutionLogItemBase? SelectedExecutionLogItem
    {
        get => _selectedExecutionLogItem;
        set
        {
            // Ignore selection of date headers - only allow action items to be selected
            if (value is ExecutionLogDateHeader)
            {
                // Reset selection to null for date headers
                this.RaiseAndSetIfChanged(ref _selectedExecutionLogItem, null);
                return;
            }
            
            this.RaiseAndSetIfChanged(ref _selectedExecutionLogItem, value);
            // When an ExecutionLogItemAction is selected, set the underlying ExecutionLogAction
            if (value is ExecutionLogItemAction itemAction)
            {
                SelectedRecentExecution = itemAction.Action;
            }
        }
    }

    private ExecutionLogItemBase? _selectedExecutionLogItem;
    private readonly ConfigRepositoryUpdater _configRepositoryUpdater;


    private void AddExecutionAudit(ScriptConfig selectedAction)
    {
        AppSettingsService.UpdateRecent(recent =>
        {
            var actionId = new ActionId(selectedAction.SourceName ?? string.Empty, selectedAction.Name, SelectedArgumentSet?.Description ?? "<default>");
            recent[$"{actionId.SourceName}__{actionId.ActionName}__{actionId.ParameterSet}"] = new RecentAction(actionId, DateTime.UtcNow);
        });
        RecentActionsRevision++;
    }

    /// <summary>
    /// Scrolls to the specified date in the execution log
    /// </summary>
    public void ScrollToDate(DateTime date)
    {
        IsDatePickerVisible = false;
        ScrollToDateAction?.Invoke(date);
    }

    public void CloseJob(object arg)
    {
        if (arg is RunningJobViewModel job)
        {
            job.CancelExecution();
            RunningJobs.Remove(job);
        }
    }

    public void CloseAllFinished()
    {
        var finishedJobs = RunningJobs.Where(job => job.Status != RunningJobStatus.Running).ToList();
        foreach (var job in finishedJobs)
        {
            job.CancelExecution();
            RunningJobs.Remove(job);
        }
    }

    public void CloseAllFailed()
    {
        var failedJobs = RunningJobs.Where(job => job.Status == RunningJobStatus.Failed).ToList();
        foreach (var job in failedJobs)
        {
            job.CancelExecution();
            RunningJobs.Remove(job);
        }
    }

    public void CloseAllCancelled()
    {
        var cancelledJobs = RunningJobs.Where(job => job.Status == RunningJobStatus.Cancelled).ToList();
        foreach (var job in cancelledJobs)
        {
            job.CancelExecution();
            RunningJobs.Remove(job);
        }
    }

    private static string[] SplitCommand(string command)
    {
        command = command.Trim();

        if (string.IsNullOrWhiteSpace(command))
        {
            return new[] {string.Empty, string.Empty};
        }

        if (command.StartsWith('\''))
        {
            return command.TrimStart('\'').Split('\'', 2);
        }
        
        if (command.StartsWith('\"'))
        {
            return command.TrimStart('\"').Split('\"', 2);
        }

        return command.Split(' ', 2);
    }
    
    private static InlineCollection CreateSimpleFormattedCommand(string command)
    {
        var collection = new InlineCollection();
        collection.Add(new Run(command));
        return collection;
    }

    private static IReadOnlyList<Run> FormatParameterValues(string command, IEnumerable<string> parameterValues)
    {
        var highlighted = new bool[command.Length];

        foreach (var value in parameterValues.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct())
        {
            var searchStart = 0;
            while (searchStart < command.Length)
            {
                var matchStart = command.IndexOf(value, searchStart, StringComparison.Ordinal);
                if (matchStart < 0)
                {
                    break;
                }

                Array.Fill(highlighted, true, matchStart, value.Length);
                searchStart = matchStart + value.Length;
            }
        }

        var runs = new List<Run>();
        var runStart = 0;
        while (runStart < command.Length)
        {
            var isHighlighted = highlighted[runStart];
            var runEnd = runStart + 1;
            while (runEnd < command.Length && highlighted[runEnd] == isHighlighted)
            {
                runEnd++;
            }

            runs.Add(new Run(command[runStart..runEnd])
            {
                Foreground = isHighlighted ? ParameterBrush : Brushes.White
            });
            runStart = runEnd;
        }

        return runs;
    }
}

public record RecentAction(ActionId ActionId, DateTime Timestamp);

public record ActionId(string SourceName, string ActionName, string ParameterSet);

public class CategoryFilterOption : ReactiveObject
{
    public CategoryFilterOption(string key, string displayName, bool isFavorite)
    {
        Key = key;
        DisplayName = displayName;
        IsFavorite = isFavorite;
    }

    public string Key { get; }
    public string DisplayName { get; }
    public bool IsFavorite { get; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        private set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }

    private bool _isDimmed;
    public bool IsDimmed
    {
        get => _isDimmed;
        private set => this.RaiseAndSetIfChanged(ref _isDimmed, value);
    }

    public void UpdateState(string selectedFilter)
    {
        IsSelected = Key == selectedFilter;
        IsDimmed = selectedFilter != MainWindowViewModel.AllCategoryFilter && !IsSelected;
    }
}

public class ScriptConfigGroupWrapper
{
    public string Name { get; set; }
    public IEnumerable<TaggedScriptConfig> Children { get; set; }
}

public record TaggedScriptConfig(
    string Tag,
    string Name,
    ScriptConfig Config,
    ArgumentSet ArgumentSet = null,
    bool IsFavorite = false)
{
    public string IconName => ArgumentSet?.Description == "<default>" ?"fa-scroll":"fa-list-ul";
    public string IconColor => ArgumentSet?.Description == "<default>" ? "#3baced" : "#ff8c00";
    public bool HasCategories => Config.Categories is { Count: > 0 };
}

