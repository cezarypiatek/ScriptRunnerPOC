using ScriptRunner.GUI.ViewModels;
using Xunit;

namespace ScriptRunner.GUI.Tests;

public class VaultEditorTests
{
    [Fact]
    public void NewEntryIsPersistedOnlyOnSaveAndItsKeyIsThenLocked()
    {
        var stored = new List<VaultEntry>();
        var writes = 0;
        var vm = new VaultViewModel(() => stored, entries => { stored = entries; writes++; });
        vm.AddNewVaultEntry();
        vm.Draft!.Name = "NewKey";
        vm.Draft.Secret = "secret";
        Assert.Empty(vm.Entries);
        Assert.Empty(stored);
        Assert.False(vm.IsKeyReadOnly);

        Assert.True(vm.TrySaveEntry());
        Assert.Equal(1, writes);
        Assert.Equal("NewKey", Assert.Single(stored).Name);
        Assert.True(vm.IsKeyReadOnly);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Same(Assert.Single(vm.Entries), vm.SelectedEntry);

        vm.Draft.Name = "Renamed";
        Assert.False(vm.TrySaveEntry());
        Assert.Equal(1, writes);
        Assert.Equal("NewKey", stored[0].Name);
    }

    [Fact]
    public void EditingAndCancellingDoNotChangeSavedEntry()
    {
        var original = new VaultEntry { Name = "Key", Secret = "original" };
        var stored = new List<VaultEntry> { original };
        var vm = new VaultViewModel(() => stored, entries => stored = entries);
        vm.SelectedEntry = original;
        vm.Draft!.Secret = "edited";
        vm.Draft.ValidForDays = 30;
        Assert.Equal("original", original.Secret);
        Assert.Null(original.ExpiresAt);
        Assert.True(vm.HasUnsavedChanges);
        Assert.False(vm.CanNavigate);
        vm.SelectedEntry = null;
        Assert.Same(original, vm.SelectedEntry);

        vm.CancelEditing();
        Assert.Equal("original", vm.Draft!.Secret);
        Assert.Null(vm.Draft.ExpiresAt);
        Assert.False(vm.HasUnsavedChanges);

        vm.Draft.Secret = "saved";
        Assert.True(vm.TrySaveEntry());
        Assert.Equal("saved", original.Secret);
        Assert.Equal("saved", Assert.Single(stored).Secret);
        Assert.True(vm.IsKeyReadOnly);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!reserved")]
    [InlineData("Existing")]
    public void InvalidNewKeyDoesNotWriteVault(string key)
    {
        var writes = 0;
        var vm = new VaultViewModel(() => new[] { new VaultEntry { Name = "Existing" } }, _ => writes++);
        vm.AddNewVaultEntry();
        vm.Draft!.Name = key;
        Assert.False(vm.TrySaveEntry());
        Assert.NotEmpty(vm.ErrorMessage!);
        Assert.Equal(0, writes);
        Assert.True(vm.IsNewEntry);
    }

    [Fact]
    public void FailedSaveKeepsDraftAndOriginalAndAllowsRetry()
    {
        var original = new VaultEntry { Name = "Key", Secret = "original" };
        var fail = true;
        var vm = new VaultViewModel(() => new[] { original }, _ =>
        {
            if (fail) throw new IOException("Write failed");
        });
        vm.SelectedEntry = original;
        vm.Draft!.Secret = "changed";
        Assert.False(vm.TrySaveEntry());
        Assert.Equal("original", original.Secret);
        Assert.Equal("changed", vm.Draft.Secret);
        Assert.True(vm.HasUnsavedChanges);
        fail = false;
        Assert.True(vm.TrySaveEntry());
        Assert.Equal("changed", original.Secret);
    }

    [Fact]
    public void SaveAndDeletePreserveLatestHiddenEntries()
    {
        var original = new VaultEntry { Name = "Key" };
        var stored = new List<VaultEntry> { original };
        var vm = new VaultViewModel(() => stored, entries => stored = entries);
        stored.Add(new VaultEntry { Name = "!managed", Secret = "latest" });
        vm.SelectedEntry = original;
        vm.Draft!.Secret = "new";
        Assert.True(vm.TrySaveEntry());
        Assert.Equal("latest", stored.Single(entry => entry.Name == "!managed").Secret);
        Assert.True(vm.TryDeleteSelectedEntry());
        Assert.Equal("!managed", Assert.Single(stored).Name);
        Assert.Empty(vm.Entries);
        Assert.Null(vm.Draft);
    }

    [Fact]
    public void CancelNewEntryDiscardsItWithoutWriting()
    {
        var writes = 0;
        var vm = new VaultViewModel(() => Array.Empty<VaultEntry>(), _ => writes++);
        vm.AddNewVaultEntry();
        vm.Draft!.Name = "Draft";
        vm.CancelEditing();
        Assert.Empty(vm.Entries);
        Assert.Null(vm.Draft);
        Assert.Equal(0, writes);
        Assert.True(vm.CanNavigate);
    }

    [Fact]
    public void ReadFailureDisablesEditingAndWrites()
    {
        var writes = 0;
        var vm = new VaultViewModel(() => throw new IOException("Read failed"), _ => writes++);
        vm.AddNewVaultEntry();
        Assert.NotNull(vm.LoadError);
        Assert.False(vm.CanManageEntries);
        Assert.Null(vm.Draft);
        Assert.False(vm.TrySaveEntry());
        Assert.Equal(0, writes);
    }
}
