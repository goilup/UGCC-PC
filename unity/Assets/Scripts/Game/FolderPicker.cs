// FolderPicker.cs -- Windows' own "select folder" dialog (IFileOpenDialog with
// FOS_PICKFOLDERS, through COM), for choosing the game data folder.  Modal:
// the game's loop waits while it is open.  Null when cancelled, or when the
// dialog is not available (another platform, a COM failure).
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Ugcc
{
	public static class FolderPicker
	{
		public static string Pick(string title, string start)
		{
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
			try {
				IFileDialog d = (IFileDialog)new FileOpenDialogCom();
				try {
					uint opts;
					d.GetOptions(out opts);
					d.SetOptions(opts | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
					if (!string.IsNullOrEmpty(title)) d.SetTitle(title);
					if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) {
						IShellItem folder;
						Guid iid = typeof(IShellItem).GUID;
						if (SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out folder) == 0 && folder != null) d.SetFolder(folder);
					}
					if (d.Show(GetActiveWindow()) != 0) return null;           // cancelled
					IShellItem item;
					d.GetResult(out item);
					IntPtr p;
					item.GetDisplayName(SIGDN_FILESYSPATH, out p);
					string path = Marshal.PtrToStringUni(p);
					Marshal.FreeCoTaskMem(p);
					return path;
				} finally {
					Marshal.ReleaseComObject(d);
				}
			} catch (Exception e) {
				UnityEngine.Debug.LogWarning("folder picker: " + e.Message);
				return null;
			}
#else
			return null;
#endif
		}

		/// <summary>Windows' own "open file" dialog: a file of the kinds `filter` names ("Audio", "*.wav;*.opus"),
		/// starting in `start` (a folder).  Null when cancelled or not available.</summary>
		public static string PickFile(string title, string start, string filterName, string filterSpec)
		{
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
			IntPtr specs = IntPtr.Zero, name = IntPtr.Zero, spec = IntPtr.Zero;
			try {
				IFileDialog d = (IFileDialog)new FileOpenDialogCom();
				try {
					uint opts;
					d.GetOptions(out opts);
					d.SetOptions(opts | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_FILEMUSTEXIST);
					if (!string.IsNullOrEmpty(title)) d.SetTitle(title);
					if (!string.IsNullOrEmpty(filterSpec)) {
						// one COMDLG_FILTERSPEC { LPCWSTR name; LPCWSTR spec; }
						name = Marshal.StringToCoTaskMemUni(filterName ?? filterSpec);
						spec = Marshal.StringToCoTaskMemUni(filterSpec);
						specs = Marshal.AllocCoTaskMem(2 * IntPtr.Size);
						Marshal.WriteIntPtr(specs, 0, name);
						Marshal.WriteIntPtr(specs, IntPtr.Size, spec);
						d.SetFileTypes(1, specs);
					}
					if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) {
						IShellItem folder;
						Guid iid = typeof(IShellItem).GUID;
						if (SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out folder) == 0 && folder != null) d.SetFolder(folder);
					}
					if (d.Show(GetActiveWindow()) != 0) return null;           // cancelled
					IShellItem item;
					d.GetResult(out item);
					IntPtr p;
					item.GetDisplayName(SIGDN_FILESYSPATH, out p);
					string path = Marshal.PtrToStringUni(p);
					Marshal.FreeCoTaskMem(p);
					return path;
				} finally {
					Marshal.ReleaseComObject(d);
				}
			} catch (Exception e) {
				UnityEngine.Debug.LogWarning("file picker: " + e.Message);
				return null;
			} finally {
				if (specs != IntPtr.Zero) Marshal.FreeCoTaskMem(specs);
				if (name != IntPtr.Zero) Marshal.FreeCoTaskMem(name);
				if (spec != IntPtr.Zero) Marshal.FreeCoTaskMem(spec);
			}
#else
			return null;
#endif
		}

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
		const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_PATHMUSTEXIST = 0x800, FOS_FILEMUSTEXIST = 0x1000;
		const uint SIGDN_FILESYSPATH = 0x80058000;

		[DllImport("user32.dll")] static extern IntPtr GetActiveWindow();

		[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
		static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, out IShellItem item);

		[ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
		class FileOpenDialogCom { }

		// IFileDialog (derives from IModalWindow: Show first); the vtable order matters
		[ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		interface IFileDialog
		{
			[PreserveSig] int Show(IntPtr parent);
			void SetFileTypes(uint count, IntPtr specs);
			void SetFileTypeIndex(uint index);
			void GetFileTypeIndex(out uint index);
			void Advise(IntPtr events, out uint cookie);
			void Unadvise(uint cookie);
			void SetOptions(uint fos);
			void GetOptions(out uint fos);
			void SetDefaultFolder(IShellItem item);
			void SetFolder(IShellItem item);
			void GetFolder(out IShellItem item);
			void GetCurrentSelection(out IShellItem item);
			void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
			void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
			void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
			void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
			void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
			void GetResult(out IShellItem item);
			void AddPlace(IShellItem item, int where);
			void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string ext);
			void Close(int hr);
			void SetClientGuid(ref Guid guid);
			void ClearClientData();
			void SetFilter(IntPtr filter);
		}

		[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		interface IShellItem
		{
			void BindToHandler(IntPtr bindCtx, ref Guid bhid, ref Guid riid, out IntPtr ppv);
			void GetParent(out IShellItem parent);
			void GetDisplayName(uint sigdn, out IntPtr name);
			void GetAttributes(uint mask, out uint attribs);
			void Compare(IShellItem other, uint hint, out int order);
		}
#endif
	}
}
