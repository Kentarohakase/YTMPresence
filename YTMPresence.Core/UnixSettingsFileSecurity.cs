using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace YTMPresence.Core;

internal static class UnixSettingsFileSecurity
{
  private const UnixFileMode DirectoryMode =
      UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
  internal const UnixFileMode FileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

  private const ushort FileTypeMask = 0xF000;
  private const ushort RegularFileType = 0x8000;
  private const ushort DirectoryFileType = 0x4000;

  internal static void EnsureDirectory(string path, bool isAppDirectory = false)
  {
    if (OperatingSystem.IsWindows())
    {
      Directory.CreateDirectory(path);
      return;
    }

    Directory.CreateDirectory(path, DirectoryMode);
    ValidateOwnerAndType(path, GetStatus(path), DirectoryFileType);
    if (File.GetUnixFileMode(path) == DirectoryMode)
      return;

    // A caller can pass a custom path. Never chmod a shared parent such as
    // the working directory. Only repair the application's dedicated folder.
    if (!isAppDirectory)
      throw new UnauthorizedAccessException($"Use a private settings directory (0700): '{path}'.");

    SetMode(path, DirectoryFileType, DirectoryMode);
  }

  internal static bool EnsureFileIfExists(string path)
  {
    if (OperatingSystem.IsWindows())
      return File.Exists(path);

    if (TryGetStatus(path) is not { } status)
      return false;

    ValidateOwnerAndType(path, status, RegularFileType);
    if (File.GetUnixFileMode(path) != FileMode)
      SetMode(path, RegularFileType, FileMode);
    return true;
  }

  internal static void EnsureFile(string path)
  {
    if (!OperatingSystem.IsWindows() && !EnsureFileIfExists(path))
      throw new FileNotFoundException("The settings file does not exist.", path);
  }

  [UnsupportedOSPlatform("windows")]
  private static void SetMode(string path, ushort type, UnixFileMode mode)
  {
    File.SetUnixFileMode(path, mode);
    ValidateOwnerAndType(path, GetStatus(path), type);
    if (File.GetUnixFileMode(path) != mode)
      throw new IOException($"Could not enforce private Unix permissions on '{path}'.");
  }

  private static void ValidateOwnerAndType(string path, PathStatus status, ushort type)
  {
    if ((status.Mode & FileTypeMask) != type)
      throw new IOException($"Refusing unsafe settings path '{path}'.");

    if (status.UserId != GetEffectiveUserId())
      throw new UnauthorizedAccessException($"Refusing settings path not owned by the current user: '{path}'.");
  }

  private static PathStatus GetStatus(string path) =>
      TryGetStatus(path) ?? throw new FileNotFoundException("The settings path does not exist.", path);

  private static PathStatus? TryGetStatus(string path)
  {
    if (OperatingSystem.IsLinux())
    {
      const int atCurrentDirectory = -100;
      const int atSymlinkNoFollow = 0x100;
      const uint typeAndUserId = 0x0001 | 0x0008;
      if (Statx(atCurrentDirectory, path, atSymlinkNoFollow, typeAndUserId, out var linux) == 0)
      {
        if ((linux.Mask & typeAndUserId) != typeAndUserId)
          throw new IOException($"Missing Unix ownership or file type for '{path}'.");
        return new PathStatus(linux.UserId, linux.Mode);
      }
    }
    else if (OperatingSystem.IsMacOS())
    {
      // Only Intel uses the suffixed symbol for the 64-bit inode ABI.
      MacStat mac;
      var result = RuntimeInformation.ProcessArchitecture == Architecture.X64
          ? LStatInode64(path, out mac)
          : LStat(path, out mac);
      if (result == 0)
        return new PathStatus(mac.UserId, mac.Mode);
    }
    else
    {
      throw new PlatformNotSupportedException(
          "Settings persistence is supported on Windows, Linux, and macOS.");
    }

    const int noSuchFile = 2;
    var error = Marshal.GetLastPInvokeError();
    if (error == noSuchFile)
      return null;

    throw new IOException($"Could not inspect Unix settings path '{path}' (errno {error}).");
  }

  private readonly record struct PathStatus(uint UserId, ushort Mode);

  // The native calls write the full structure. Map only the fields we use.
  [StructLayout(LayoutKind.Explicit, Size = 256)]
  private struct LinuxStatx
  {
    [FieldOffset(0)] public uint Mask;
    [FieldOffset(20)] public uint UserId;
    [FieldOffset(28)] public ushort Mode;
  }

  [StructLayout(LayoutKind.Explicit, Size = 144)]
  private struct MacStat
  {
    [FieldOffset(4)] public ushort Mode;
    [FieldOffset(16)] public uint UserId;
  }

  [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
  private static extern int Statx(
      int directory, string path, int flags, uint mask, out LinuxStatx status);

  [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)]
  private static extern int LStatInode64(string path, out MacStat status);

  [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
  private static extern int LStat(string path, out MacStat status);

  [DllImport("libc", EntryPoint = "geteuid")]
  private static extern uint GetEffectiveUserId();
}
