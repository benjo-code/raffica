namespace Raffica.Hosting.Saving;

/// <summary>A path the user chose in the Save as picker and whether a file stood there when the picker answered (the picker confirmed replacing it).</summary>
/// <param name="Path">The path.</param>
/// <param name="Existed">True for an existing file the user agreed to replace; false for a name that did not exist, so a file that appears later is refused instead of replaced.</param>
internal sealed record SavePick(string Path, bool Existed);
