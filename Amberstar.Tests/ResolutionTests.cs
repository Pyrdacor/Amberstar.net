using Amberstar.Game;

namespace Amberstar.Tests;

public sealed class ResolutionTests
{
	[Theory]
	[InlineData(1920, 1080, 640, 960, 1280)]
	[InlineData(1920, 1200, 640, 960, 1280, 1600)]
	[InlineData(2560, 1440, 640, 960, 1280, 1600, 1920)]
	[InlineData(3840, 2160, 640, 960, 1280, 1600, 1920, 2240, 2560, 2880, 3200)]
	[InlineData(5120, 2880, 640, 960, 1280, 1600, 1920, 2240, 2560, 2880, 3200, 3520, 3840, 4160)]
	public void AllWindowsWhichFitOnTheMonitorAreAvailable(int monitorWidth, int monitorHeight, params int[] widths)
	{
		var resolutions = Resolution.ForMonitor(monitorWidth, monitorHeight);

		Assert.Equal(widths, resolutions.Select(resolution => resolution.Width));
		Assert.All(resolutions, resolution => Assert.Equal(resolution.Width * 5, resolution.Height * 8));
		Assert.All(resolutions, resolution => Assert.True(resolution.Width < monitorWidth && resolution.Height < monitorHeight));
	}

	[Theory]
	[InlineData(1920, 1080, 640, 960, 1280)]
	[InlineData(1600, 1200, 640, 960, 1280)]
	[InlineData(1280, 1024, 320, 640, 960)]
	[InlineData(1024, 768, 320, 640)]
	[InlineData(2560, 1440, 640, 960, 1280, 1600)]
	public void TheWindowsOfTheAspectRatio4To3AreMultiplesOf320x240(int monitorWidth, int monitorHeight, params int[] widths)
	{
		var resolutions = Resolution.ForMonitor(monitorWidth, monitorHeight, AspectRatio.Classic);

		Assert.Equal(widths, resolutions.Select(resolution => resolution.Width));
		Assert.All(resolutions, resolution => Assert.Equal(resolution.Width * 3, resolution.Height * 4));
		Assert.All(resolutions, resolution => Assert.True(resolution.Width < monitorWidth && resolution.Height < monitorHeight));
	}

	[Theory]
	[InlineData(320, 200, 320)]
	[InlineData(1920, 1080, 1280)]
	[InlineData(2560, 1440, 1600)]
	[InlineData(3840, 2160, 2560)]
	[InlineData(5120, 1440, 1600)]
	[InlineData(5120, 2880, 3200)]
	public void TheDefaultWindowLeavesSpaceOnTheMonitor(int monitorWidth, int monitorHeight, int width)
	{
		var resolutions = Resolution.ForMonitor(monitorWidth, monitorHeight);

		Assert.Equal(width, resolutions[Resolution.GetDefaultIndex(resolutions, monitorHeight)].Width);
	}

	[Theory]
	[InlineData(800, 600, 2)]
	[InlineData(320, 200, 1)]
	public void SmallMonitorsHaveLessWindowSizes(int monitorWidth, int monitorHeight, int count)
	{
		Assert.Equal(count, Resolution.ForMonitor(monitorWidth, monitorHeight).Length);
	}
}
