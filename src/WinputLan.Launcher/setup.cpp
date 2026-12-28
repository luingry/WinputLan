// The program the user confirms in the UAC prompt of the SwissTechKnife module:
//   WinputLan.AdminSetup.exe enable|disable|network "<module data folder>"
// The module package lives in a folder any program of the same user can write, so nothing from it runs here.
// The files go to a new admin-only folder, each one checked against the SHA-256 list built into this program,
// and only that copy runs with administrator rights. This program is never copied there.
#include "common.h"
#include <bcrypt.h>

using namespace winput;

namespace {

struct PackageFile { const wchar_t* path; const char* sha256; };
const PackageFile kPackage[] = {
#include "package.inc"
    { nullptr, nullptr }
};

constexpr wchar_t kRootName[] = L"Winput LAN (SwissTechKnife)";

#ifdef WINPUTLAN_TEST
constexpr wchar_t kFolderSecurity[] = L"D:P(A;OICI;FA;;;WD)";
#else
// Administrators and SYSTEM only; everyone else reads. OWNER RIGHTS keeps an owner from getting more than that.
constexpr wchar_t kFolderSecurity[] = L"O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)(A;OICI;0x1200a9;;;OW)";
#endif

bool SecureRoot(std::wstring& root) {
#ifdef WINPUTLAN_TEST
    wchar_t folder[MAX_PATH] = {};
    if (GetEnvironmentVariableW(L"WINPUTLAN_TEST_ROOT", folder, MAX_PATH) == 0) return false;
    root = std::wstring(folder) + L"\\" + kRootName;
    return true;
#else
    std::wstring programs;
    if (!KnownFolder(FOLDERID_ProgramFiles, programs)) return false;
    root = programs + L"\\" + kRootName;
    return true;
#endif
}

bool CreateProtectedDirectory(const std::wstring& path) {
    SECURITY_ATTRIBUTES attributes = { sizeof attributes, nullptr, FALSE };
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(kFolderSecurity, SDDL_REVISION_1, &attributes.lpSecurityDescriptor, nullptr)) return false;
    const bool ok = CreateDirectoryW(path.c_str(), &attributes) != FALSE;
    LocalFree(attributes.lpSecurityDescriptor);
    return ok;
}

// Never follows a reparse point: removes the link, not what it points to.
void RemoveTree(const std::wstring& path) {
    const DWORD attributes = GetFileAttributesW(path.c_str());
    if (attributes == INVALID_FILE_ATTRIBUTES) return;
    if ((attributes & FILE_ATTRIBUTE_DIRECTORY) == 0) {
        if ((attributes & FILE_ATTRIBUTE_READONLY) != 0) SetFileAttributesW(path.c_str(), FILE_ATTRIBUTE_NORMAL);
        DeleteFileW(path.c_str());
        return;
    }
    if ((attributes & FILE_ATTRIBUTE_REPARSE_POINT) == 0) {
        WIN32_FIND_DATAW entry = {};
        HANDLE find = FindFirstFileW((path + L"\\*").c_str(), &entry);
        if (find != INVALID_HANDLE_VALUE) {
            do {
                if (wcscmp(entry.cFileName, L".") != 0 && wcscmp(entry.cFileName, L"..") != 0) RemoveTree(path + L"\\" + entry.cFileName);
            } while (FindNextFileW(find, &entry));
            FindClose(find);
        }
    }
    RemoveDirectoryW(path.c_str());
}

class Sha256 {
public:
    Sha256() { ok_ = BCryptCreateHash(BCRYPT_SHA256_ALG_HANDLE, &hash_, nullptr, 0, nullptr, 0, 0) >= 0; }
    ~Sha256() { if (hash_ != nullptr) BCryptDestroyHash(hash_); }
    Sha256(const Sha256&) = delete;
    Sha256& operator=(const Sha256&) = delete;
    void Add(BYTE* data, DWORD size) { ok_ = ok_ && BCryptHashData(hash_, data, size, 0) >= 0; }
    bool Matches(const char* expected) {
        BYTE digest[32] = {};
        if (!ok_ || BCryptFinishHash(hash_, digest, sizeof digest, 0) < 0 || strlen(expected) != 64) return false;
        char text[65] = {};
        for (int index = 0; index < 32; ++index) sprintf_s(text + index * 2, 3, "%02x", digest[index]);
        return strcmp(text, expected) == 0;
    }
private:
    BCRYPT_HASH_HANDLE hash_ = nullptr;
    bool ok_ = false;
};

// Hashes the very bytes it writes, so a file that changes meanwhile cannot pass the check.
bool CopyVerified(const std::wstring& source, const std::wstring& target, const char* sha256) {
    HANDLE input = CreateFileW(source.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    if (input == INVALID_HANDLE_VALUE) return false;
    SECURITY_ATTRIBUTES attributes = { sizeof attributes, nullptr, FALSE };
#ifndef WINPUTLAN_TEST
    // Permissions come from the folder; the owner is always the Administrators group, whatever the local policy.
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(L"O:BA", SDDL_REVISION_1, &attributes.lpSecurityDescriptor, nullptr)) { CloseHandle(input); return false; }
#endif
    HANDLE output = CreateFileW(target.c_str(), GENERIC_WRITE, 0, &attributes, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (attributes.lpSecurityDescriptor != nullptr) LocalFree(attributes.lpSecurityDescriptor);
    if (output == INVALID_HANDLE_VALUE) { CloseHandle(input); return false; }
    std::vector<BYTE> buffer(1 << 16);
    Sha256 hash;
    bool ok = true;
    for (;;) {
        DWORD read = 0, written = 0;
        if (!ReadFile(input, buffer.data(), static_cast<DWORD>(buffer.size()), &read, nullptr)) { ok = false; break; }
        if (read == 0) break;
        hash.Add(buffer.data(), read);
        if (!WriteFile(output, buffer.data(), read, &written, nullptr) || written != read) { ok = false; break; }
    }
    // The module compares date and size to tell whether this copy matches its package.
    FILETIME modified = {};
    ok = ok && hash.Matches(sha256) && GetFileTime(input, nullptr, nullptr, &modified) && SetFileTime(output, nullptr, nullptr, &modified);
    CloseHandle(output);
    CloseHandle(input);
    return ok;
}

bool CopyPackage(const std::wstring& source, const std::wstring& target) {
    if (kPackage[0].path == nullptr || !CreateProtectedDirectory(target)) return false;
    for (const PackageFile* file = kPackage; file->path != nullptr; ++file) {
        const std::wstring relative = file->path;
        for (size_t slash = relative.find(L'\\'); slash != std::wstring::npos; slash = relative.find(L'\\', slash + 1))
            if (!CreateProtectedDirectory(target + L"\\" + relative.substr(0, slash)) && GetLastError() != ERROR_ALREADY_EXISTS) return false;
        if (!CopyVerified(source + L"\\" + relative, target + L"\\" + relative, file->sha256)) return false;
    }
    return true;
}

// The folder of an earlier version may exist. Keep it only as an ordinary folder of an administrator, and give
// it the current permissions.
bool PrepareRoot(const std::wstring& root) {
    if (CreateProtectedDirectory(root)) return true;
    if (GetLastError() != ERROR_ALREADY_EXISTS) return false;
#ifdef WINPUTLAN_TEST
    return true;
#else
    if (!IsProtected(root, FILE_DELETE_CHILD | DELETE | WRITE_DAC | WRITE_OWNER | FILE_WRITE_DATA | GENERIC_ALL | GENERIC_WRITE)) return false;
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(kFolderSecurity, SDDL_REVISION_1, &descriptor, nullptr)) return false;
    PSID owner = nullptr;
    PACL dacl = nullptr;
    BOOL present = FALSE, defaulted = FALSE;
    const bool ok = GetSecurityDescriptorOwner(descriptor, &owner, &defaulted) && GetSecurityDescriptorDacl(descriptor, &present, &dacl, &defaulted)
        && SetNamedSecurityInfoW(const_cast<PWSTR>(root.c_str()), SE_FILE_OBJECT,
            OWNER_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION | PROTECTED_DACL_SECURITY_INFORMATION, owner, nullptr, dacl, nullptr) == ERROR_SUCCESS;
    LocalFree(descriptor);
    return ok;
#endif
}

// Everything but the current program and its settings: files of earlier versions and folders left by a failed run.
void RemoveLeftovers(const std::wstring& root) {
    WIN32_FIND_DATAW entry = {};
    HANDLE find = FindFirstFileW((root + L"\\*").c_str(), &entry);
    if (find == INVALID_HANDLE_VALUE) return;
    do {
        const wchar_t* name = entry.cFileName;
        if (wcscmp(name, L".") != 0 && wcscmp(name, L"..") != 0 && _wcsicmp(name, L"app") != 0 && _wcsicmp(name, L"data") != 0)
            RemoveTree(root + L"\\" + name);
    } while (FindNextFileW(find, &entry));
    FindClose(find);
}

bool IsDataFolder(const std::wstring& path) {
    return path.size() > 3 && path[1] == L':' && path[2] == L'\\' && path.find(L'"') == std::wstring::npos && path.find(L'/') == std::wstring::npos;
}

}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int) {
    if (__argc != 3) return kBadArguments;
    const std::wstring action = __wargv[1];
    std::wstring data = __wargv[2];
    if (action != L"enable" && action != L"disable" && action != L"network") return kBadArguments;
    while (data.size() > 3 && data.back() == L'\\') data.pop_back();
    if (!IsDataFolder(data)) return kBadArguments;
#ifndef WINPUTLAN_TEST
    if (!IsElevated()) return kNotElevated;
#endif

    std::wstring root;
    const std::wstring source = DirectoryOf(ModulePath());
    if (source.empty() || !SecureRoot(root) || !PrepareRoot(root)) return kInstallFailed;

    const std::wstring staging = root + L"\\new-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(GetTickCount64());
    const std::wstring arguments = L"--hosted-admin " + action + L" --data \"" + data + L"\"";
    int code = kPackageMismatch;
    if (CopyPackage(source, staging)) {
        std::wstring program = staging;
        code = kOk;
        if (action == L"enable") {
            const std::wstring app = root + L"\\app";
            const std::wstring previous = staging + L"-old";
            const bool hadApp = GetFileAttributesW(app.c_str()) != INVALID_FILE_ATTRIBUTES;
            if ((hadApp && !MoveFileExW(app.c_str(), previous.c_str(), 0)) || !MoveFileExW(staging.c_str(), app.c_str(), 0)) {
                if (hadApp && GetFileAttributesW(app.c_str()) == INVALID_FILE_ATTRIBUTES) MoveFileExW(previous.c_str(), app.c_str(), 0);
                code = kInstallFailed;
            }
            program = app;
        }
        if (code == kOk) code = RunClean(program + L"\\" + kHostedName, arguments, true);
    }
    RemoveLeftovers(root);
    RemoveDirectoryW(root.c_str()); // only succeeds when nothing is installed
    return code;
}
