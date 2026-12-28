#include "common.h"
#include <map>

namespace winput {

namespace {

// Any of these on a file or folder lets the holder change what runs from it.
constexpr ACCESS_MASK kChangeRights = FILE_WRITE_DATA | FILE_APPEND_DATA | FILE_WRITE_EA | FILE_WRITE_ATTRIBUTES |
    FILE_DELETE_CHILD | DELETE | WRITE_DAC | WRITE_OWNER | GENERIC_WRITE | GENERIC_ALL;
// On a parent folder only replacing the child matters; every user may create new folders in C:\.
constexpr ACCESS_MASK kReplaceRights = FILE_DELETE_CHILD | DELETE | WRITE_DAC | WRITE_OWNER | GENERIC_ALL;

bool IsTrustedSid(PSID sid) {
    if (IsWellKnownSid(sid, WinLocalSystemSid) || IsWellKnownSid(sid, WinBuiltinAdministratorsSid)) return true;
    PSID installer = nullptr;
    if (!ConvertStringSidToSidW(L"S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", &installer)) return false;
    const bool same = EqualSid(sid, installer) != FALSE;
    LocalFree(installer);
    return same;
}

struct Less {
    bool operator()(const std::wstring& a, const std::wstring& b) const {
        return CompareStringOrdinal(a.c_str(), -1, b.c_str(), -1, TRUE) == CSTR_LESS_THAN;
    }
};

bool IsVolumeRoot(const std::wstring& path) { return path.size() <= 3; }

}

std::wstring ModulePath() {
    std::wstring path(MAX_PATH, L'\0');
    for (;;) {
        const DWORD length = GetModuleFileNameW(nullptr, &path[0], static_cast<DWORD>(path.size()));
        if (length == 0) return std::wstring();
        if (length < path.size()) { path.resize(length); return path; }
        path.resize(path.size() * 2);
    }
}

std::wstring DirectoryOf(const std::wstring& path) {
    const size_t slash = path.find_last_of(L'\\');
    if (slash == std::wstring::npos) return std::wstring();
    return path.substr(0, slash == 2 ? 3 : slash); // keep the slash of "C:\"
}

bool KnownFolder(REFKNOWNFOLDERID id, std::wstring& path) {
    PWSTR raw = nullptr;
    const bool ok = SUCCEEDED(SHGetKnownFolderPath(id, KF_FLAG_DONT_VERIFY, nullptr, &raw));
    if (ok) path = raw;
    CoTaskMemFree(raw);
    return ok && !path.empty();
}

bool IsElevated() {
    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return false;
    TOKEN_ELEVATION elevation = {};
    DWORD size = 0;
    const bool ok = GetTokenInformation(token, TokenElevation, &elevation, sizeof elevation, &size) != FALSE;
    CloseHandle(token);
    return ok && elevation.TokenIsElevated != 0;
}

bool ParseProcessId(const wchar_t* text, DWORD& id) {
    unsigned long long value = 0;
    size_t length = 0;
    for (; text[length] != L'\0'; ++length) {
        if (text[length] < L'0' || text[length] > L'9' || length == 10) return false;
        value = value * 10 + static_cast<unsigned>(text[length] - L'0');
    }
    if (length == 0 || value == 0 || value > MAXDWORD) return false;
    id = static_cast<DWORD>(value);
    return true;
}

bool IsProtected(const std::wstring& path, ACCESS_MASK forbidden) {
    HANDLE handle = CreateFileW(path.c_str(), READ_CONTROL | FILE_READ_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (handle == INVALID_HANDLE_VALUE) return false;
    BY_HANDLE_FILE_INFORMATION info = {};
    PSID owner = nullptr;
    PACL dacl = nullptr;
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    bool ok = GetFileInformationByHandle(handle, &info) && (info.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) == 0
        && GetSecurityInfo(handle, SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION, &owner, nullptr, &dacl, nullptr, &descriptor) == ERROR_SUCCESS
        && owner != nullptr && dacl != nullptr && IsTrustedSid(owner);
    for (DWORD index = 0; ok && index < dacl->AceCount; ++index) {
        void* raw = nullptr;
        if (!GetAce(dacl, index, &raw)) { ok = false; break; }
        const auto header = static_cast<const ACE_HEADER*>(raw);
        // Applies only to future children, and every existing child is checked on its own.
        if ((header->AceFlags & INHERIT_ONLY_ACE) != 0) continue;
        if (header->AceType == ACCESS_DENIED_ACE_TYPE) continue;
        if (header->AceType != ACCESS_ALLOWED_ACE_TYPE) { ok = false; break; }
        const auto ace = static_cast<ACCESS_ALLOWED_ACE*>(raw);
        if ((ace->Mask & forbidden) != 0 && !IsTrustedSid(&ace->SidStart)) ok = false;
    }
    if (descriptor != nullptr) LocalFree(descriptor);
    CloseHandle(handle);
    return ok;
}

static bool IsProtectedContent(const std::wstring& directory) {
    if (!IsProtected(directory, kChangeRights)) return false;
    WIN32_FIND_DATAW entry = {};
    HANDLE find = FindFirstFileW((directory + L"\\*").c_str(), &entry);
    if (find == INVALID_HANDLE_VALUE) return false;
    bool ok = true;
    do {
        if (wcscmp(entry.cFileName, L".") == 0 || wcscmp(entry.cFileName, L"..") == 0) continue;
        const std::wstring child = directory + L"\\" + entry.cFileName;
        ok = (entry.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0 ? IsProtectedContent(child) : IsProtected(child, kChangeRights);
    } while (ok && FindNextFileW(find, &entry));
    ok = ok && GetLastError() == ERROR_NO_MORE_FILES;
    FindClose(find);
    return ok;
}

bool IsProtectedTree(const std::wstring& directory) {
    if (directory.size() < 3 || directory[1] != L':' || IsVolumeRoot(directory) || !IsProtectedContent(directory)) return false;
    for (std::wstring parent = DirectoryOf(directory); !IsVolumeRoot(parent); parent = DirectoryOf(parent))
        if (parent.empty() || !IsProtected(parent, kReplaceRights)) return false;
    return true;
}

std::wstring CleanEnvironment() {
    std::map<std::wstring, std::wstring, Less> values;
    // A null token gives the machine-wide variables only. Take the known ones and nothing else.
    static const wchar_t* const machine[] = {
        L"ALLUSERSPROFILE", L"CommonProgramFiles", L"CommonProgramFiles(x86)", L"CommonProgramW6432", L"COMPUTERNAME",
        L"NUMBER_OF_PROCESSORS", L"OS", L"PATHEXT", L"PROCESSOR_ARCHITECTURE", L"PROCESSOR_IDENTIFIER", L"PROCESSOR_LEVEL",
        L"PROCESSOR_REVISION", L"ProgramData", L"ProgramFiles", L"ProgramFiles(x86)", L"ProgramW6432", L"PUBLIC" };
    void* block = nullptr;
    if (CreateEnvironmentBlock(&block, nullptr, FALSE)) {
        for (const wchar_t* item = static_cast<const wchar_t*>(block); *item != L'\0'; item += wcslen(item) + 1) {
            const wchar_t* equals = wcschr(item + 1, L'=');
            if (equals == nullptr) continue;
            const std::wstring name(item, equals);
            for (const wchar_t* known : machine)
                if (_wcsicmp(name.c_str(), known) == 0) values[name] = equals + 1;
        }
        DestroyEnvironmentBlock(block);
    }

    wchar_t windows[MAX_PATH] = {};
    if (GetSystemWindowsDirectoryW(windows, MAX_PATH) != 0) {
        const std::wstring root = windows;
        const std::wstring system = root + L"\\System32";
        values[L"SystemRoot"] = root;
        values[L"windir"] = root;
        values[L"SystemDrive"] = root.substr(0, 2);
        values[L"ComSpec"] = system + L"\\cmd.exe";
        values[L"Path"] = system + L";" + root + L";" + system + L"\\Wbem";
        values[L"TEMP"] = values[L"TMP"] = root + L"\\Temp"; // the app moves to its own protected folder
    }

    std::wstring folder;
    if (KnownFolder(FOLDERID_Profile, folder)) {
        values[L"USERPROFILE"] = folder;
        if (folder.size() > 3 && folder[1] == L':') { values[L"HOMEDRIVE"] = folder.substr(0, 2); values[L"HOMEPATH"] = folder.substr(2); }
    }
    if (KnownFolder(FOLDERID_RoamingAppData, folder)) values[L"APPDATA"] = folder;
    if (KnownFolder(FOLDERID_LocalAppData, folder)) values[L"LOCALAPPDATA"] = folder;
    wchar_t user[256] = {};
    DWORD length = ARRAYSIZE(user);
    if (GetUserNameW(user, &length)) values[L"USERNAME"] = user;

    std::wstring result;
    for (const auto& value : values) { result += value.first + L"=" + value.second; result.push_back(L'\0'); }
    result.push_back(L'\0');
    return result;
}

int RunClean(const std::wstring& exe, const std::wstring& arguments, bool wait) {
    std::wstring environment = CleanEnvironment();
    std::wstring command = L"\"" + exe + L"\" " + arguments;
    const std::wstring directory = DirectoryOf(exe);
    STARTUPINFOW startup = {};
    startup.cb = sizeof startup;
    PROCESS_INFORMATION process = {};
    if (!CreateProcessW(exe.c_str(), &command[0], nullptr, nullptr, FALSE, CREATE_UNICODE_ENVIRONMENT, &environment[0],
            directory.c_str(), &startup, &process)) return kStartFailed;
    AllowSetForegroundWindow(process.dwProcessId);
    DWORD code = 0;
    if (wait) {
        WaitForSingleObject(process.hProcess, INFINITE);
        if (!GetExitCodeProcess(process.hProcess, &code)) code = kStartFailed;
    }
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return static_cast<int>(code);
}

}
