using System.IO;

namespace SRT.Core;

/// <summary>
/// What an error says, never nothing. .NET can throw a FileNotFoundException with an empty message (a part of the app that couldn't be
/// loaded): the Log got blank [Error] lines and the window said "That didn't work: ?".
/// </summary>
public static class ErrorWords
{
    /// <summary>
    /// The message of the error at the bottom of <paramref name="ex"/>. With an empty one: the error's type, and for a file that couldn't
    /// be found or loaded its name too ("FileNotFoundException: System.Private.Windows.Core"), without the folder. In English, for the Log.
    /// </summary>
    public static string Of(Exception ex)
    {
        if (ex == null) return "unknown error";
        var e = ex.GetBaseException();
        if (!string.IsNullOrWhiteSpace(e.Message)) return e.Message;
        var file = e switch { FileNotFoundException f => f.FileName, FileLoadException f => f.FileName, BadImageFormatException f => f.FileName, _ => null };
        // An assembly comes with its whole name ("X, Version=10.0.0.0, Culture=..."), a file with its path
        var name = file == null ? "" : Path.GetFileName((file.Split(", Version=", 2)[0]).Trim());
        return name.Length == 0 ? e.GetType().Name : e.GetType().Name + ": " + name;
    }
}
