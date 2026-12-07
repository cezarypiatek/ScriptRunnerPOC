using System.Collections.Specialized;
using ScriptRunner.GUI.ViewModels;
using ScriptRunner.GUI.Settings;
using Xunit;

namespace ScriptRunner.GUI.Tests;

public class VaultViewModelTests
{
    [Fact]
    public void TypingNewKeyDoesNotRemoveOrReplaceItsRow()
    {
        var viewModel = new VaultViewModel();
        for (var index = 0; index < 100; index++)
        {
            viewModel.Entries.Add(new VaultEntry { Name = $"Existing-{index}" });
        }

        viewModel.AddNewVaultEntry();
        var newEntry = viewModel.Draft!;
        var rows = viewModel.FilteredEntries;
        var changes = new List<NotifyCollectionChangedAction>();
        ((INotifyCollectionChanged)rows).CollectionChanged += (_, args) => changes.Add(args.Action);

        foreach (var name in new[] { "N", "Ne", "New", "", "Renamed" })
        {
            newEntry.Name = name;
            Assert.Same(rows, viewModel.FilteredEntries);
            Assert.Equal(100, rows.Count);
            Assert.DoesNotContain(newEntry, rows);
        }

        Assert.Empty(changes);
        Assert.Equal("Existing-99", viewModel.Entries[99].Name);
        Assert.True(viewModel.TrySaveEntry());
        Assert.Equal(101, rows.Count);
        Assert.Equal("Renamed", rows[100].Name);
    }

    [Fact]
    public void RenamingKeyUpdatesSearchMembershipWithoutRecreatingMatchingRows()
    {
        var viewModel = new VaultViewModel();
        var entry = new VaultEntry { Name = "Match" };
        viewModel.Entries.Add(entry);
        viewModel.KeyFilter = "match";
        var changes = new List<NotifyCollectionChangedAction>();
        ((INotifyCollectionChanged)viewModel.FilteredEntries).CollectionChanged +=
            (_, args) => changes.Add(args.Action);

        entry.Name = "Match-more";
        Assert.Empty(changes);
        Assert.Same(entry, Assert.Single(viewModel.FilteredEntries));

        entry.Name = "Other";
        Assert.Empty(viewModel.FilteredEntries);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove }, changes);

        changes.Clear();
        entry.Name = "Match-again";
        Assert.Same(entry, Assert.Single(viewModel.FilteredEntries));
        Assert.Equal(new[] { NotifyCollectionChangedAction.Add }, changes);
    }
    [Fact]
    public void ListsAndUnlinksOnlyBindingsForSelectedSecret()
    {
        var first = new VaultBinding { ActionName = "Deploy", ParameterName = "Token", VaultKey = "key" };
        var preset = new VaultBinding { ActionName = "Deploy", ParameterName = "Token", VaultKey = "key", ParameterSetName = "Production" };
        var other = new VaultBinding { ActionName = "Other", ParameterName = "Password", VaultKey = "other" };
        var stored = new List<VaultBinding> { first, preset, other };
        var entry = new VaultEntry { Name = "key" };
        var vm = new VaultViewModel(() => new[] { entry }, _ => { }, () => stored.ToList(), b => stored.Remove(b));

        vm.SelectedEntry = entry;
        Assert.Equal(2, vm.Bindings.Count);
        Assert.Equal("*", first.PresetDisplay);
        Assert.Equal("Production", preset.PresetDisplay);
        vm.UnlinkBinding(first);
        Assert.DoesNotContain(first, stored);
        Assert.Contains(preset, vm.Bindings);
        Assert.Contains(other, stored);
        vm.SelectedEntry = null;
        Assert.Empty(vm.Bindings);
    }

    [Fact]
    public void FailedUnlinkKeepsBindingAndReportsError()
    {
        var binding = new VaultBinding { ActionName = "Deploy", ParameterName = "Token", VaultKey = "key" };
        var entry = new VaultEntry { Name = "key" };
        var vm = new VaultViewModel(() => new[] { entry }, _ => { }, () => new() { binding }, _ => throw new InvalidOperationException("write failed"));
        vm.SelectedEntry = entry;
        vm.UnlinkBinding(binding);
        Assert.Single(vm.Bindings);
        Assert.Contains("write failed", vm.ErrorMessage);
    }
}
