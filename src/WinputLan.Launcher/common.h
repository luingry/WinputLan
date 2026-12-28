// Shared by WinputLan.Launcher.exe (what the scheduled tasks run) and WinputLan.AdminSetup.exe (what the user
// confirms in the UAC prompt). Native and statically linked, so neither depends on anything a user account
// can configure for .NET programs, and everything they load comes from System32 (/DEPENDENTLOADFLAG).
#pragma once
#include <windows.h>
#include <aclapi.h>
#include <sddl.h>
#include <shlobj.h>
#include <userenv.h>
#include <string>
#include <vector>

namespace winput {

constexpr wchar_t kLauncherName[] = L"WinputLan.Launcher.exe";
constexpr wchar_t kHostedName[] = L"WinputLan.Hosted.exe";
constexpr wchar_t kStandaloneName[] = L"WinputLan.exe";

enum ExitCode : int {
    kOk = 0,
    kBadArguments = 2,
    kNotProtected = 5,
    kStartFailed = 6,
    kNotElevated = 7,
    kPackageMismatch = 8,
    kInstallFailed = 9,
};

std::wstring ModulePath();
std::wstring DirectoryOf(const std::wstring& path);
bool KnownFolder(REFKNOWNFOLDERID id, std::wstring& path);
bool IsElevated();

// Digits only, 1..4294967295.
bool ParseProcessId(const wchar_t* text, DWORD& id);

// True when only administrators, SYSTEM or TrustedInstaller can change the folder, anything inside it, or
// replace it through one of its parents, and no part of it is a reparse point.
bool IsProtectedTree(const std::wstring& directory);
bool IsProtected(const std::wstring& path, ACCESS_MASK forbidden);

// The environment for the app: machine-wide values and the user's folders, all taken from Windows itself.
// Nothing is inherited from this process or from the user's own variables.
std::wstring CleanEnvironment();

// Starts exe in its own folder with the clean environment. Waits and returns its exit code, or 0 without waiting.
int RunClean(const std::wstring& exe, const std::wstring& arguments, bool wait);

}
