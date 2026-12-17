using MonoMod.RuntimeDetour;

namespace BepInEx.Preloader.RuntimeFixes
{
	/// <summary>
	///     Works around MonoMod not caching its fallback native detour platform.
	/// </summary>
	internal static class MonoModDetourFix
	{
		public static void Apply()
		{
			// When no OS-specific native detour platform can be created, DetourHelper.Native
			// returns the fallback (X86/ARM) platform without storing it in _Native, while
			// still marking initialization as complete. The next access then returns null,
			// which makes MonoMod fail with NullReferenceException on detour creation.
			//
			// Old Unity Mono runtimes hit this on Linux: MonoPosixHelper is not resolved
			// by its short name, and Environment.SystemPageSize does not exist yet, so both
			// wrappers fail and the fallback platform is returned. Cache it explicitly so
			// every later access reuses the same platform.
			var native = DetourHelper.Native;
			if (native != null)
				DetourHelper.Native = native;
		}
	}
}
