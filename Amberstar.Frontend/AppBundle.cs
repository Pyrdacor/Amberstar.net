namespace Amberstar.Frontend;

/// <summary>
/// The app bundle of macOS (created by Mac/create-app.sh). The executable is in Amberstar.net.app/Contents/MacOS.
/// </summary>
public static class AppBundle
{
	/// <summary>
	/// Returns the folder Contents/Resources of the bundle or null if the executable is not in a bundle.
	/// </summary>
	public static string? GetResourceFolder(string executableFolder)
	{
		var folder = new DirectoryInfo(Path.TrimEndingDirectorySeparator(executableFolder));
		var contents = folder.Parent;

		return folder.Name == "MacOS" && contents?.Name == "Contents" && contents.Parent?.Extension == ".app"
			? Path.Combine(contents.FullName, "Resources")
			: null;
	}
}
