using EnsembleRoot.Saving;
using Xunit;

namespace EnsembleRoot.Tests;

public class Dev615Tests
{
	[Theory]
	[InlineData("{}")]
	[InlineData("""{"FormatVersion":2,"Structures":[{}]}""")]
	[InlineData("""{"FormatVersion":2,"Structures":[{"Parts":[{"LocalRotation":[0,0,0,0]}]}]}""")]
	[InlineData("""{"FormatVersion":2,"Structures":[{"Parts":[null]}]}""")]
	public void InvalidWorldUsesHealthyBackup(string corrupt)
	{
		var dir = Directory.CreateTempSubdirectory();
		try
		{
			var path = Path.Combine(dir.FullName, "world.ensw.json");
			Assert.True(OpenWorldSaveStore.SaveAtomic(path + ".bak", new(), out _));
			File.WriteAllText(path, corrupt);
			Assert.True(OpenWorldSaveStore.TryLoadWithBackupFallback(path, out var world, out var backup, out _));
			Assert.True(backup);
			Assert.NotNull(world);
		}
		finally { dir.Delete(true); }
	}

	[Fact]
	public void FutureSaveIsPreservedEvenIfItsSchemaChanges()
	{
		var dir = Directory.CreateTempSubdirectory();
		try
		{
			const string future = """{"FormatVersion":3,"Vehicles":[]}""";
			var path = Path.Combine(dir.FullName, "world.ensw.json");
			File.WriteAllText(path, future);
			Assert.False(OpenWorldSaveStore.SaveAtomic(path, new(), out _));
			Assert.Equal(future, File.ReadAllText(path));
			Assert.Empty(dir.GetFiles("*.tmp"));
		}
		finally { dir.Delete(true); }
	}
}
