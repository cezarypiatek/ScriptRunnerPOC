using System.Collections.Specialized;
using ScriptRunner.GUI.ViewModels;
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
        var newEntry = viewModel.Entries.Last();
        var rows = viewModel.FilteredEntries;
        var changes = new List<NotifyCollectionChangedAction>();
        ((INotifyCollectionChanged)rows).CollectionChanged += (_, args) => changes.Add(args.Action);

        foreach (var name in new[] { "N", "Ne", "New", "", "Renamed" })
        {
            newEntry.Name = name;
            Assert.Same(rows, viewModel.FilteredEntries);
            Assert.Equal(101, rows.Count);
            Assert.Same(newEntry, rows[100]);
        }

        Assert.Empty(changes);
        Assert.Equal("Existing-99", viewModel.Entries[99].Name);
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
}
