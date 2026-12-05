using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Raffica.Core.Printing;
using Raffica.Shell.Localization;

namespace Raffica.Hosting.Printing.Windows;

/// <summary>The printable area of a device context: its resolution and size in device pixels.</summary>
/// <param name="DpiX">Horizontal dots per inch.</param>
/// <param name="DpiY">Vertical dots per inch.</param>
/// <param name="WidthPixels">Width of the printable area in pixels.</param>
/// <param name="HeightPixels">Height of the printable area in pixels.</param>
internal readonly record struct GdiPageArea(int DpiX, int DpiY, int WidthPixels, int HeightPixels)
{
    private const double PointsPerInch = 72;

    /// <summary>Gets the printable area in points.</summary>
    public PaperArea Points => new(WidthPixels * PointsPerInch / DpiX, HeightPixels * PointsPerInch / DpiY);
}

/// <summary>
/// One GDI print job on a printer device context: start, pages, finish, and abort when it is disposed unfinished. It never
/// deletes the device context (the ticket owns it) and is used by one thread.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class GdiPrintDocument : IDisposable
{
    private const int MaxDocumentNameLength = 255;

    private readonly nint _context;
    private bool _finished;
    private bool _disposed;

    private GdiPrintDocument(nint context, GdiPageArea area)
    {
        _context = context;
        Area = area;
    }

    /// <summary>Gets the printable area of the device context.</summary>
    public GdiPageArea Area { get; }

    /// <summary>Starts a document.</summary>
    /// <param name="deviceContext">The printer <c>HDC</c>.</param>
    /// <param name="documentName">The spooler name of the job (cut to 255 characters).</param>
    /// <param name="outputFile">A file to print into instead of the printer, or <see langword="null"/>.</param>
    /// <exception cref="PrintException">The printer reports no resolution or refuses the document.</exception>
    public static GdiPrintDocument Start(nint deviceContext, string documentName, string? outputFile)
    {
        var dpiX = Gdi.GetDeviceCaps(deviceContext, Gdi.LogicalPixelsX);
        var dpiY = Gdi.GetDeviceCaps(deviceContext, Gdi.LogicalPixelsY);
        var width = Gdi.GetDeviceCaps(deviceContext, Gdi.HorizontalResolution);
        var height = Gdi.GetDeviceCaps(deviceContext, Gdi.VerticalResolution);
        if (dpiX <= 0 || dpiY <= 0 || width <= 0 || height <= 0)
        {
            throw new PrintException(ShellStrings.PrintErrorStart);
        }

        StartDocument(deviceContext, documentName, outputFile);
        return new GdiPrintDocument(deviceContext, new GdiPageArea(dpiX, dpiY, width, height));
    }

    /// <summary>Starts a page.</summary>
    /// <exception cref="PrintException">The spooler refuses the page.</exception>
    public void StartPage()
    {
        if (Gdi.StartPage(_context) <= 0)
        {
            throw new PrintException(ShellStrings.PrintErrorPage, new Win32Exception(Marshal.GetLastWin32Error()));
        }
    }

    /// <summary>Ends the page that was started.</summary>
    /// <exception cref="PrintException">The spooler refuses the page.</exception>
    public void EndPage()
    {
        if (Gdi.EndPage(_context) <= 0)
        {
            throw new PrintException(ShellStrings.PrintErrorPage, new Win32Exception(Marshal.GetLastWin32Error()));
        }
    }

    /// <summary>Ends the document and hands it to the spooler.</summary>
    /// <exception cref="PrintException">The spooler refuses the document.</exception>
    public void Finish()
    {
        if (Gdi.EndDoc(_context) <= 0)
        {
            throw new PrintException(ShellStrings.PrintErrorPage, new Win32Exception(Marshal.GetLastWin32Error()));
        }

        _finished = true;
    }

    /// <summary>Aborts a document that was started and not finished.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_finished)
        {
            Gdi.AbortDoc(_context);
        }
    }

    private static unsafe void StartDocument(nint context, string documentName, string? outputFile)
    {
        var name = documentName.Length > MaxDocumentNameLength ? documentName[..MaxDocumentNameLength] : documentName;
        fixed (char* namePointer = name)
        fixed (char* outputPointer = outputFile)
        {
            var info = new DocInfo
            {
                Size = sizeof(DocInfo),
                DocName = namePointer,
                Output = outputFile is null ? null : outputPointer,
            };
            if (Gdi.StartDoc(context, &info) <= 0)
            {
                throw new PrintException(ShellStrings.PrintErrorStart, new Win32Exception(Marshal.GetLastWin32Error()));
            }
        }
    }
}
