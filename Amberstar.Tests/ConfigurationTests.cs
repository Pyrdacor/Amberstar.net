using Amberstar.Frontend;
using Amberstar.Game;

namespace Amberstar.Tests;

public sealed class ConfigurationTests
{
	[Fact]
	public void TheSettingsAreSavedAndLoaded()
	{
		var path = Path.Combine(Path.GetTempPath(), $"Amberstar.net-Settings-{Guid.NewGuid():N}.txt");

		try
		{
			new Configuration { Resolution = 2, WindowMode = WindowMode.BorderlessWindow, AspectRatio = AspectRatio.Classic, CampRegeneration = 50 }.Save(path);

			var configuration = new Configuration();
			configuration.Load(path);

			Assert.Equal(2, configuration.Resolution);
			Assert.Equal(WindowMode.BorderlessWindow, configuration.WindowMode);
			Assert.Equal(AspectRatio.Classic, configuration.AspectRatio);
			Assert.Equal(50, configuration.CampRegeneration);
		}
		finally
		{
			File.Delete(path);
		}
	}

	[Theory]
	[InlineData("WindowWidth=960", 960)]
	[InlineData("WindowWidth=4160", 3200)] // doesn't fit on the monitor
	[InlineData("Resolution=0", 3200)] // index of the 3 largest windows (older versions)
	public void TheWindowSizeIsLoadedByItsWidth(string line, int width)
	{
		var path = Path.Combine(Path.GetTempPath(), $"Amberstar.net-Settings-{Guid.NewGuid():N}.txt");

		try
		{
			File.WriteAllLines(path, [line]);

			var configuration = new Configuration { Resolutions = Resolution.ForMonitor(3840, 2160) };
			configuration.Resolution = configuration.Resolutions.Length - 1;
			configuration.Load(path);

			Assert.Equal(width, configuration.Resolutions[configuration.Resolution].Width);
		}
		finally
		{
			File.Delete(path);
		}
	}

	[Fact]
	public void OlderSettingsWithoutTheAspectRatioUse16To10()
	{
		var path = Path.Combine(Path.GetTempPath(), $"Amberstar.net-Settings-{Guid.NewGuid():N}.txt");

		try
		{
			File.WriteAllLines(path, ["Resolution=1", "WindowMode=Window", "CampRegeneration=10", "AspectRatio=Unknown"]);

			var configuration = new Configuration();
			configuration.Load(path);

			Assert.Equal(AspectRatio.Wide, configuration.AspectRatio);
		}
		finally
		{
			File.Delete(path);
		}
	}
}
