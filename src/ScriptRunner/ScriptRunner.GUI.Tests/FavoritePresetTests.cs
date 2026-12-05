using ScriptRunner.GUI.ScriptConfigs;
using ScriptRunner.GUI.Settings;
using ScriptRunner.GUI.ViewModels;
using Xunit;

namespace ScriptRunner.GUI.Tests;

public class FavoritePresetTests
{
    [Fact]
    public async Task SearchFavoritesTreatsDefaultAndNamedPresetsIndependently()
    {
        var first = new ScriptConfig
        {
            Name = "Build", SourceName = "one",
            PredefinedArgumentSets = new List<ArgumentSet>
            {
                new() { Description = "<default>" },
                new() { Description = "Debug" },
                new() { Description = "Release" }
            }
        };
        var second = new ScriptConfig
        {
            Name = "Build", SourceName = "two",
            PredefinedArgumentSets = new List<ArgumentSet>
            {
                new() { Description = "<default>" },
                new() { Description = "Debug" }
            }
        };
        var viewModel = new SearchBoxViewModel(
            new[] { first, second }, Array.Empty<RecentAction>(),
            new[] { first.FullName }, favoritePresets: new[] { new FavoritePreset(second.FullName, "Debug") });
        viewModel.SelectedCategoryFilter = MainWindowViewModel.FavoritesCategoryFilter;
        await Task.Delay(600);

        var favorites = viewModel.FilteredActionList.ToArray();
        Assert.Equal(2, favorites.Length);
        Assert.Contains(favorites, item => item.Config == first && item.ArgumentSet.Description == "<default>");
        Assert.Contains(favorites, item => item.Config == second && item.ArgumentSet.Description == "Debug");
        Assert.Equal("Presets: 1/3", viewModel.PresetCountText);
    }
}
