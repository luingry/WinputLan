// What the scheduled tasks run. Starts the app next to it, with fixed arguments and a clean environment, and
// accepts nothing else: whoever may start a task may also choose what fills its $(ArgN) placeholders.
//   --task <host pid> --show|--hidden     on-demand task of the SwissTechKnife module
//   --logon                               sign-in task of the standalone app
//   --relaunch <pid> [--startup] [--setup]  UAC prompt of the standalone app
//   --check                               is this folder fit for a task that runs with administrator rights?
#include "common.h"

using namespace winput;

namespace {

bool Is(const wchar_t* text, const wchar_t* value) { return wcscmp(text, value) == 0; }

bool FolderIsProtected(const std::wstring& directory) {
#ifdef WINPUTLAN_TEST
    (void)directory;
    return true;
#else
    return IsProtectedTree(directory);
#endif
}

}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int) {
    const int count = __argc;
    wchar_t** const values = __wargv;
    const std::wstring directory = DirectoryOf(ModulePath());
    if (count < 2 || directory.empty()) return kBadArguments;

    if (Is(values[1], L"--check")) return count != 2 ? kBadArguments : FolderIsProtected(directory) ? kOk : kNotProtected;

#ifdef WINPUTLAN_TEST
    if (Is(values[1], L"--check-path") && count == 3) return IsProtectedTree(values[2]) ? kOk : kNotProtected;
#endif

    if (Is(values[1], L"--task")) {
        DWORD parent = 0;
        if (count != 4 || !ParseProcessId(values[2], parent)) return kBadArguments;
        const bool show = Is(values[3], L"--show");
        if (!show && !Is(values[3], L"--hidden")) return kBadArguments;
        if (!FolderIsProtected(directory)) return kNotProtected;
        // Waits, so the task counts as running for as long as the app does.
        return RunClean(directory + L"\\" + kHostedName,
            L"--hosted --admin-state --parent " + std::to_wstring(parent) + (show ? L" --show" : L" --hidden"), true);
    }

    if (Is(values[1], L"--logon")) {
        if (count != 2) return kBadArguments;
        if (!FolderIsProtected(directory)) return kNotProtected;
        return RunClean(directory + L"\\" + kStandaloneName, L"--admin-state --startup", true);
    }

    if (Is(values[1], L"--relaunch")) {
        DWORD previous = 0;
        if (count < 3 || count > 5 || !ParseProcessId(values[2], previous)) return kBadArguments;
        std::wstring arguments = L"--admin-state --elevated-relaunch --handover-from " + std::to_wstring(previous);
        for (int index = 3; index < count; ++index) {
            if (Is(values[index], L"--startup")) arguments += L" --startup";
            else if (Is(values[index], L"--setup")) arguments += L" --setup-state";
            else return kBadArguments;
        }
        return RunClean(directory + L"\\" + kStandaloneName, arguments, false);
    }

    return kBadArguments;
}
