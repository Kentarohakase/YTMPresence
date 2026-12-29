using System.Runtime.InteropServices;

namespace YTMPresence.Core;

internal static class UnixSettingsFileSecurity
{
  internal const UnixFileMode DirectoryMode =
      UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
  internal const UnixFileMode FileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

  private const int AtFileDescriptorCurrentWorkingDirectory = -100;
  private const int AtSymbolicLinkNoFollow = 0x100;
  private const uint StatxType = 0x0001;
  private const uint StatxUserId = 0x0008;
  private const int PathNotFoundError = 2;
  private const int NativeStatusBufferSize = 256;
  private const ushort FileTypeMask = 0xF000;
  private const ushort RegularFileType = 0x8000;
  private const ushort DirectoryFileType = 0x4000;

  internal static void EnsureDirectory(string path)
  {
    if (OperatingSystem.IsWindows())
    {
      Directory.CreateDirectory(path);
      return;
    }

    Directory.CreateDirectory(path, DirectoryMode);
    EnsurePath(path, DirectoryFileType, DirectoryMode);
  }

  internal static bool EnsureFileIfExists(string path)
  {
    if (OperatingSystem.IsWindows())
      return File.Exists(path);

    if (!TryGetPathStatus(path, out var status))
      return false;

    EnsurePath(path, RegularFileType, FileMode, status);
    return true;
  }

  internal static void EnsureFile(string path)
  {
    if (OperatingSystem.IsWindows())
      return;

    if (!TryGetPathStatus(path, out var status))
      throw new FileNotFoundException("The settings file does not exist.", path);

    EnsurePath(path, RegularFileType, FileMode, status);
  }

  private static void EnsurePath(
      string path,
      ushort expectedFileType,
      UnixFileMode expectedMode,
      UnixPathStatus? initialStatus = null)
  {
    var status = initialStatus ?? GetPathStatus(path);
    ValidateOwnerAndType(path, status, expectedFileType);

    File.SetUnixFileMode(path, expectedMode);

    status = GetPathStatus(path);
    ValidateOwnerAndType(path, status, expectedFileType);
    if (File.GetUnixFileMode(path) != expectedMode)
      throw new IOException($"Could not enforce private Unix permissions on '{path}'.");
  }

  private static void ValidateOwnerAndType(
      string path,
      UnixPathStatus status,
      ushort expectedFileType)
  {
    if (status.FileType != expectedFileType)
      throw new IOException($"Refusing unsafe settings path '{path}'.");

    if (status.OwnerUserId != GetEffectiveUserId())
      throw new UnauthorizedAccessException($"Refusing settings path not owned by the current user: '{path}'.");
  }

  private static UnixPathStatus GetPathStatus(string path)
  {
    if (TryGetPathStatus(path, out var status))
      return status;

    throw new FileNotFoundException("The settings path does not exist.", path);
  }

  private static bool TryGetPathStatus(string path, out UnixPathStatus status)
  {
    if (OperatingSystem.IsLinux())
      return TryGetLinuxPathStatus(path, out status);

    if (OperatingSystem.IsMacOS())
      return TryGetMacPathStatus(path, out status);

    throw new PlatformNotSupportedException(
        "Secure settings persistence is supported on Windows, Linux, and macOS.");
  }

  private static bool TryGetLinuxPathStatus(string path, out UnixPathStatus status)
  {
    var buffer = Marshal.AllocHGlobal(NativeStatusBufferSize);
    try
    {
      if (Statx(
          AtFileDescriptorCurrentWorkingDirectory,
          path,
          AtSymbolicLinkNoFollow,
          StatxType | StatxUserId,
          buffer) != 0)
      {
        var error = Marshal.GetLastPInvokeError();
        if (error == PathNotFoundError)
        {
          status = default;
          return false;
        }

        throw new IOException($"Could not inspect Unix settings path '{path}' (errno {error}).");
      }

      var returnedFields = unchecked((uint)Marshal.ReadInt32(buffer, 0));
      if ((returnedFields & (StatxType | StatxUserId)) != (StatxType | StatxUserId))
        throw new IOException($"Unix did not return ownership and type for settings path '{path}'.");

      var ownerUserId = unchecked((uint)Marshal.ReadInt32(buffer, 20));
      var mode = unchecked((ushort)Marshal.ReadInt16(buffer, 28));
      status = new UnixPathStatus(ownerUserId, (ushort)(mode & FileTypeMask));
      return true;
    }
    finally
    {
      Marshal.FreeHGlobal(buffer);
    }
  }

  private static bool TryGetMacPathStatus(string path, out UnixPathStatus status)
  {
    var buffer = Marshal.AllocHGlobal(NativeStatusBufferSize);
    try
    {
      // Modern macOS uses the 64-bit inode ABI; its mode and uid fields are
      // fixed at offsets 4 and 16 in struct stat.
      if (LStatInode64(path, buffer) != 0)
      {
        var error = Marshal.GetLastPInvokeError();
        if (error == PathNotFoundError)
        {
          status = default;
          return false;
        }

        throw new IOException($"Could not inspect Unix settings path '{path}' (errno {error}).");
      }

      var mode = unchecked((ushort)Marshal.ReadInt16(buffer, 4));
      var ownerUserId = unchecked((uint)Marshal.ReadInt32(buffer, 16));
      status = new UnixPathStatus(ownerUserId, (ushort)(mode & FileTypeMask));
      return true;
    }
    finally
    {
      Marshal.FreeHGlobal(buffer);
    }
  }

  [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
  private static extern int Statx(
      int directoryFileDescriptor,
      [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
      int flags,
      uint mask,
      IntPtr statusBuffer);

  [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)]
  private static extern int LStatInode64(
      [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
      IntPtr statusBuffer);

  [DllImport("libc", EntryPoint = "geteuid")]
  private static extern uint GetEffectiveUserId();

  private readonly record struct UnixPathStatus(uint OwnerUserId, ushort FileType);
}
