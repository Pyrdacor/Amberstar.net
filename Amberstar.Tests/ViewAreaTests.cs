using Amberstar.Frontend;

namespace Amberstar.Tests;

public sealed class ViewAreaTests
{
	[Theory]
	[InlineData(1280, 800, 0, 0, 1280, 800)] // same aspect ratio
	[InlineData(1920, 1080, 96, 0, 1728, 1080)] // bars at the sides
	[InlineData(1000, 1000, 0, 187, 1000, 625)] // bars at the top and bottom
	public void TheAspectRatioIsKept(int windowWidth, int windowHeight, int x, int y, int width, int height)
	{
		Assert.Equal(new ViewArea(x, y, width, height), ViewArea.Calculate(windowWidth, windowHeight));
	}

	[Theory]
	[InlineData(1600, 1200, 0, 0, 1600, 1200)] // same aspect ratio
	[InlineData(1280, 1024, 0, 32, 1280, 960)] // 5:4 monitor: small bars at the top and bottom
	[InlineData(1920, 1080, 240, 0, 1440, 1080)] // bars at the sides
	public void TheAspectRatio4To3ShowsTheRowsHigher(int windowWidth, int windowHeight, int x, int y, int width, int height)
	{
		Assert.Equal(new ViewArea(x, y, width, height), ViewArea.Calculate(windowWidth, windowHeight, Amberstar.Game.AspectRatio.Classic));
	}

	[Fact]
	public void MousePositionsWithTheAspectRatio4To3()
	{
		var area = ViewArea.Calculate(1280, 1024, Amberstar.Game.AspectRatio.Classic);

		// the 200 rows of the game are 960 pixels high
		Assert.Equal((160.0f, 100.0f), area.ToVirtual(640, 32 + 480));
		Assert.Equal((0.0f, 199.0f), area.ToVirtual(0, 1023));
		Assert.Equal((640.0f, 32.0f + 480.0f), area.FromVirtual(160, 100));
	}

	[Fact]
	public void MousePositionsRespectTheBars()
	{
		var area = ViewArea.Calculate(1920, 1080);

		Assert.Equal((0.0f, 0.0f), area.ToVirtual(96, 0));
		Assert.Equal((160.0f, 100.0f), area.ToVirtual(960, 540));
		// on the bars
		Assert.Equal((0.0f, 100.0f), area.ToVirtual(10, 540));
		Assert.Equal((319.0f, 100.0f), area.ToVirtual(1900, 540));
		Assert.Equal((960.0f, 540.0f), area.FromVirtual(160, 100));
	}
}
