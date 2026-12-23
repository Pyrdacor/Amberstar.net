using Amberstar.Frontend;

namespace Amberstar.Tests;

public sealed class AppBundleTests
{
	static readonly string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Games"));

	[Fact]
	public void TheResourcesOfTheBundleAreFound()
	{
		var contents = Path.Combine(root, "Amberstar.net.app", "Contents");

		// AppContext.BaseDirectory ends with a separator
		Assert.Equal(Path.Combine(contents, "Resources"), AppBundle.GetResourceFolder(Path.Combine(contents, "MacOS") + Path.DirectorySeparatorChar));
	}

	[Theory]
	[InlineData("Amberstar.net")]
	[InlineData("MacOS")]
	[InlineData("Amberstar.net/Contents/MacOS")]
	[InlineData("Amberstar.net.app/Contents/Other")]
	public void OtherFoldersAreNoBundle(string folder)
	{
		Assert.Null(AppBundle.GetResourceFolder(Path.Combine(root, folder)));
	}
}
