#define NOMINMAX
#include <windows.h>
#include <winhttp.h>
#include <shlobj.h>
#include <gdiplus.h>
#include <bcrypt.h>
#include <shellapi.h>
#include <algorithm>
#include <array>
#include <filesystem>
#include <memory>
#include <string>
#include <vector>
#include "inputs.h"
#include "pack_info.h"

namespace fs = std::filesystem;
using std::wstring;
static constexpr int Browse=101, Start=102, Resolution=103, Full=104, Dispatch=105, Save=106;
static constexpr int Directory=107, Status=108, LanguageBox=109;
static constexpr int Width=760, Height=452;
static constexpr int CoverResource=10;
static size_t localeIndex;
static HWND window;
static fs::path ini, folder, documents;
static std::unique_ptr<Gdiplus::Image> cover;
static IStream *stream;
static HFONT font, heading;
static HBRUSH background;
static bool converted;
#define MESSAGE(key, en, de, fr, es, pl, ru, cs) \
    static constexpr const wchar_t *k##key[] = { L##en, L##de, L##fr, L##es, L##pl, L##ru, L##cs };
#include "launcher_text.inc"
#undef MESSAGE
static const wchar_t *text(const wchar_t *const *row) { return row[localeIndex]; }
static HWND item(int id) { return GetDlgItem(window, id); }
static void set(int id, const wstring &value) { SetWindowTextW(item(id), value.c_str()); }
static bool checked(int id) { return SendMessageW(item(id), BM_GETCHECK, 0, 0) == BST_CHECKED; }
static void tick(int id, bool value) { SendMessageW(item(id), BM_SETCHECK, value ? BST_CHECKED : BST_UNCHECKED, 0); }
static wstring read(const wchar_t *key, const wchar_t *fallback=L"") {
    wchar_t result[32768];
    GetPrivateProfileStringW(L"Launcher", key, fallback, result, 32768, ini.c_str());
    return result;
}
static void write(const wchar_t *key, const wstring &value) {
    WritePrivateProfileStringW(L"Launcher", key, value.c_str(), ini.c_str());
}
static fs::path known(REFKNOWNFOLDERID id) {
    PWSTR data = nullptr;
    if (FAILED(SHGetKnownFolderPath(id, KF_FLAG_CREATE, nullptr, &data))) return {};
    fs::path result(data);
    CoTaskMemFree(data);
    return result;
}
static bool loadCover() {
    HRSRC res = FindResourceW(nullptr, MAKEINTRESOURCEW(CoverResource), RT_RCDATA);
    if (!res) return false;
    const DWORD size = SizeofResource(nullptr, res);
    auto memory = GlobalAlloc(GMEM_MOVEABLE, size);
    if (!memory) return false;
    memcpy(GlobalLock(memory), LockResource(LoadResource(nullptr, res)), size);
    GlobalUnlock(memory);
    if (FAILED(CreateStreamOnHGlobal(memory, TRUE, &stream))) {
        GlobalFree(memory);
        return false;
    }
    cover.reset(Gdiplus::Image::FromStream(stream));
    return cover && cover->GetLastStatus() == Gdiplus::Ok;
}
static bool hashMatches(const std::array<unsigned char, 32> &bytes, const char *expected) {
    const char digits[] = "0123456789abcdef";
    for (size_t i = 0; i < bytes.size(); ++i) {
        if (expected[i*2] != digits[bytes[i] >> 4] || expected[i*2+1] != digits[bytes[i] & 15]) return false;
    }
    return true;
}

static bool fileMatches(const fs::path &path, const char *expected) {
    HANDLE file = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr,
        OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    BCRYPT_ALG_HANDLE algorithm = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    std::array<unsigned char, 32> bytes{};
    bool good = BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0) == 0 &&
        BCryptCreateHash(algorithm, &hash, nullptr, 0, nullptr, 0, 0) == 0;
    std::vector<unsigned char> buffer(1024 * 1024);
    while (good) {
        DWORD count;
        if (!ReadFile(file, buffer.data(), DWORD(buffer.size()), &count, nullptr)) { good = false; break; }
        if (!count) break;
        good = BCryptHashData(hash, buffer.data(), count, 0) == 0;
    }
    if (good) good = BCryptFinishHash(hash, bytes.data(), DWORD(bytes.size()), 0) == 0;
    if (hash) BCryptDestroyHash(hash);
    if (algorithm) BCryptCloseAlgorithmProvider(algorithm, 0);
    CloseHandle(file);
    return good && hashMatches(bytes, expected);
}
static bool identify() {
    if (folder.empty()) return false;
    auto image = folder / L"TransRoadUSA.exe";
    converted = fileMatches(image, convertedImage);
    return converted || fileMatches(image, steamImage);
}
static wstring verifyLanguages();
static wstring verify() {
    if (!identify()) return text(kWrongVersion);
    for (const auto &file : (converted ? convertedFiles : steamFiles)) {
        if (fileMatches(folder / file.name, file.hash)) continue;
        if (converted && wstring(file.name) == L"TransRoadUSA_Data/Managed/ES2.dll" &&
            fileMatches(folder / file.name, windowsSaveHash)) continue;
        return file.name;
    }
    if (converted) {
        for (auto name : {L"dxgi.dll", L"d3d11.dll", L"winemetal.dll"}) {
            if (GetFileAttributesW((folder / name).c_str()) != INVALID_FILE_ATTRIBUTES)
                return text(kWrongRenderer);
        }
    }
    return verifyLanguages();
}
struct Language {
    const wchar_t *id, *locale, *title;
};
#define WIDE_LITERAL(s) L##s
#define LANGUAGE(id, locale, title) {WIDE_LITERAL(#id), WIDE_LITERAL(#locale), WIDE_LITERAL(title)},
static const Language catalog[] = {
#include "languages.inc"
};
#undef LANGUAGE
#undef WIDE_LITERAL

static fs::path languageDirectory() {
    return converted ? ini.parent_path() / L"Localization" : folder / L"TransRoadUSA_Data/Localization";
}

struct HttpHandle {
    HINTERNET handle;
    ~HttpHandle() { if (handle) WinHttpCloseHandle(handle); }
};

static bool downloadLanguages(std::vector<unsigned char> &archive) {
    HttpHandle session{WinHttpOpen(L"TransRoad USA Launcher/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY,
        WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0)};
    if (!session.handle) return false;
    WinHttpSetTimeouts(session.handle, 10000, 10000, 15000, 20000);
    HttpHandle server{WinHttpConnect(session.handle, L"raw.githubusercontent.com", INTERNET_DEFAULT_HTTPS_PORT, 0)};
    if (!server.handle) return false;
    HttpHandle request{WinHttpOpenRequest(server.handle, L"GET", L"" PACK_PATH, nullptr,
        WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE | WINHTTP_FLAG_REFRESH)};
    if (!request.handle ||
        !WinHttpSendRequest(request.handle, WINHTTP_NO_ADDITIONAL_HEADERS, 0, nullptr, 0, 0, 0) ||
        !WinHttpReceiveResponse(request.handle, nullptr)) return false;
    DWORD status = 0, length = sizeof(status);
    if (!WinHttpQueryHeaders(request.handle, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
        WINHTTP_HEADER_NAME_BY_INDEX, &status, &length, WINHTTP_NO_HEADER_INDEX) || status != 200) return false;
    archive.resize(PACK_SIZE + 1);
    DWORD total = 0;
    while (total < archive.size()) {
        DWORD count = 0;
        if (!WinHttpReadData(request.handle, archive.data() + total, DWORD(archive.size() - total), &count)) return false;
        if (!count) break;
        total += count;
    }
    if (total != PACK_SIZE) return false;
    BCRYPT_ALG_HANDLE algorithm = nullptr;
    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0) != 0) return false;
    std::array<unsigned char, 32> hash{};
    bool good = BCryptHash(algorithm, nullptr, 0, archive.data(), total, hash.data(), DWORD(hash.size())) == 0;
    BCryptCloseAlgorithmProvider(algorithm, 0);
    return good && hashMatches(hash, PACK_SHA256);
}

static bool installLanguages() {
    const auto directory = languageDirectory();
    std::error_code error;
    fs::create_directories(directory, error);
    if (error) return false;
    const bool installed = read(L"LanguagePack") == L"" PACK_SHA256;
    std::vector<unsigned char> archive;
    const struct { const wchar_t *name; DWORD offset, count; const char *hash; } packs[] = {
#define PACK(name, offset, length, sha) { L##name, offset, length, sha },
#include "packs.inc"
#undef PACK
    };
    for (const auto &pack : packs) {
        const auto target = directory / pack.name;
        if (installed && fileMatches(target, pack.hash)) continue;
        if (archive.empty() && !downloadLanguages(archive)) return false;
        if (pack.offset > PACK_SIZE || pack.count > PACK_SIZE - pack.offset) return false;
        auto temp = target;
        temp += L"." + std::to_wstring(GetCurrentProcessId()) + L".tmp";
        HANDLE output = CreateFileW(temp.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (output == INVALID_HANDLE_VALUE) return false;
        DWORD written = 0;
        bool good = WriteFile(output, archive.data() + pack.offset, pack.count, &written, nullptr) && written == pack.count;
        CloseHandle(output);
        if (!good || !fileMatches(temp, pack.hash) ||
            !MoveFileExW(temp.c_str(), target.c_str(), MOVEFILE_REPLACE_EXISTING)) {
            DeleteFileW(temp.c_str());
            return false;
        }
    }
    return installed || WritePrivateProfileStringW(L"Launcher", L"LanguagePack", L"" PACK_SHA256, ini.c_str());
}

static wstring verifyLanguages() {
    if (converted) return installLanguages() ? L"" : text(kPackError);
    bool found = false;
    for (const auto &entry : languageFiles) {
        auto path = folder / L"TransRoadUSA_Data/Localization" / entry.name;
        if (GetFileAttributesW(path.c_str()) == INVALID_FILE_ATTRIBUTES) continue;
        if (!fileMatches(path, entry.hash)) return path.filename().wstring();
        found = true;
    }
    return found ? L"" : text(kNoLanguage);
}

static std::vector<const Language *> installedLanguages() {
    std::vector<const Language *> result;
    for (const auto &language : catalog) {
        auto path = languageDirectory() / (wstring(language.id) + L".loca");
        DWORD attributes = GetFileAttributesW(path.c_str());
        if (attributes != INVALID_FILE_ATTRIBUTES && !(attributes & FILE_ATTRIBUTE_DIRECTORY))
            result.push_back(&language);
    }
    return result;
}

static wstring hostLanguage() {
    wchar_t locale[LOCALE_NAME_MAX_LENGTH]{};
    if (!LCIDToLocaleName(MAKELCID(GetUserDefaultUILanguage(), SORT_DEFAULT), locale, LOCALE_NAME_MAX_LENGTH, 0))
        return L"en";
    wstring name(locale);
    return name.substr(0, name.find(L'-'));
}

static const Language *chooseLanguage(const std::vector<const Language *> &available, const wstring &requested) {
    if (available.empty()) return nullptr;
    for (auto language : available) {
        if (requested == language->id) return language;
    }
    for (auto language : available) {
        if (language == &catalog[localeIndex]) return language;
    }
    for (auto language : available) {
        if (language == &catalog[0]) return language;
    }
    return available.front();
}

static const wchar_t *languageTitle(const Language *language) {
    return localeIndex == 0 && wstring(language->id) == L"german" ? L"German" : language->title;
}

static void refreshLanguages(bool valid) {
    auto combo = item(LanguageBox);
    SendMessageW(combo, CB_RESETCONTENT, 0, 0);
    if (!valid) { EnableWindow(combo, FALSE); return; }
    auto available = installedLanguages();
    const auto automatic = chooseLanguage(available, L"auto");
    if (!automatic) { EnableWindow(combo, FALSE); return; }
    if (!converted) {
        SendMessageW(combo, CB_ADDSTRING, 0, LPARAM(languageTitle(available.front())));
        SendMessageW(combo, CB_SETCURSEL, 0, 0);
        EnableWindow(combo, FALSE);
        return;
    }
    const wstring system = wstring(text(kSystem)) + L" (" + languageTitle(automatic) + L")";
    SendMessageW(combo, CB_ADDSTRING, 0, LPARAM(system.c_str()));
    auto selected = read(L"Language", L"auto");
    int index = 0;
    for (auto language : available) {
        auto row = SendMessageW(combo, CB_ADDSTRING, 0, LPARAM(languageTitle(language)));
        SendMessageW(combo, CB_SETITEMDATA, row, LPARAM(language));
        if (selected == language->id) index = int(row);
    }
    SendMessageW(combo, CB_SETCURSEL, index, 0);
    EnableWindow(combo, TRUE);
}

static wstring selectedLanguage() {
    auto combo = item(LanguageBox);
    auto index = SendMessageW(combo, CB_GETCURSEL, 0, 0);
    if (index <= 0) return L"auto";
    auto language = reinterpret_cast<const Language *>(SendMessageW(combo, CB_GETITEMDATA, index, 0));
    return language->id;
}

static void refresh() {
    set(Directory,folder.wstring());
    SendMessageW(item(Directory),EM_SETSEL,0,-1);
    SendMessageW(item(Directory),EM_SETSEL,-1,-1);
    bool valid = identify();
    if (valid && converted) {
        set(Status, text(kChecking));
        UpdateWindow(window);
    }
    if (valid && converted && !installLanguages()) {
        refreshLanguages(false);
        EnableWindow(item(Dispatch), FALSE);
        EnableWindow(item(Start), FALSE);
        set(Status, text(kPackError));
        return;
    }
    refreshLanguages(valid);
    EnableWindow(item(Dispatch), valid && converted);
    EnableWindow(item(Start), valid);
    set(Status, !valid ? text(kChooseFolder)
                       : converted ? text(kFound) : text(kSteam));
}
static void choose() {
    IFileDialog *dialog = nullptr;
    if (FAILED(CoCreateInstance(CLSID_FileOpenDialog, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&dialog)))) return;
    DWORD options;
    if (SUCCEEDED(dialog->GetOptions(&options)))
        dialog->SetOptions(options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
    if (SUCCEEDED(dialog->Show(window))) {
        IShellItem *selection = nullptr;
        if (SUCCEEDED(dialog->GetResult(&selection))) {
            PWSTR path = nullptr;
            if (SUCCEEDED(selection->GetDisplayName(SIGDN_FILESYSPATH, &path))) {
                folder = path;
                CoTaskMemFree(path);
                refresh();
            }
            selection->Release();
        }
    }
    dialog->Release();
}
static bool validSize(const wstring &value) {
    auto x = value.find(L'x');
    return x >= 3 && x <= 5 && value.size() >= x+4 && value.size() <= x+6 &&
        value.find_first_not_of(L"0123456789") == x && value.find_first_not_of(L"0123456789",x+1) == wstring::npos;
}
static int play(const wstring &size, bool full, bool dispatch, bool muted, const wstring &log, bool wait, const wstring &requested) {
    if (!validSize(size)) return 2;
    std::error_code err;
    fs::create_directories(documents, err);
    if (err) return 2;
    auto image = folder / L"TransRoadUSA.exe";
    auto x = size.find(L'x');
    wstring command = L"\"" + image.wstring() + L"\" -force-d3d11 -screen-fullscreen " + (full?L"1":L"0")
        + L" -screen-width " + size.substr(0,x) + L" -screen-height " + size.substr(x+1);
    auto language = chooseLanguage(installedLanguages(), requested);
    if (!language) return 2;
    if (converted) {
        SetEnvironmentVariableW(L"TRANSROAD_LANGUAGE", language->id);
        SetEnvironmentVariableW(L"TRANSROAD_LOCALIZATION_DIR", languageDirectory().c_str());
        command += L" -job-worker-count 2";
        SetEnvironmentVariableW(L"WINTOMAC_DESKTOP_SIZE", size.c_str());
        SetEnvironmentVariableW(L"WINTOMAC_FORCE_WINDOWED", full ? L"0" : L"1");
        SetEnvironmentVariableW(L"TRANSROAD_DISPATCH", dispatch ? L"1" : L"0");
        SetEnvironmentVariableW(L"TRANSROAD_DISPLAY_MODES", L"1280x720,1400x900,1600x900,1920x1080,2560x1440,3840x2160");
    }
    if (muted) command += L" -noaudio";
    if (!log.empty()) command += L" -logFile \"" + log + L"\"";
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    if (!CreateProcessW(image.c_str(), command.data(), nullptr, nullptr, FALSE, 0, nullptr,
                        folder.c_str(), &startup, &process)) return 2;
    CloseHandle(process.hThread);
    if (wait) WaitForSingleObject(process.hProcess, INFINITE);
    CloseHandle(process.hProcess);
    return 0;
}
static void start() {
    set(Status,text(kChecking));
    UpdateWindow(window);
    auto error = verify();
    if (!error.empty()) {
        set(Status,text(kFailed));
        MessageBoxW(window,error.c_str(),L"TransRoad USA",MB_ICONERROR);
        return;
    }
    wchar_t size[32];
    GetWindowTextW(item(Resolution),size,32);
    write(L"Folder",folder.wstring());
    write(L"Resolution",size);
    write(L"Fullscreen",checked(Full)?L"1":L"0");
    write(L"Dispatcher",checked(Dispatch)?L"1":L"0");
    const wstring language = converted ? selectedLanguage() : L"auto";
    if (converted) write(L"Language",language);
    if (play(size,checked(Full),checked(Dispatch),false,L"",false,language)) {
        set(Status,text(kLaunchError));
        return;
    }
    DestroyWindow(window);
}
static HWND control(const wchar_t *kind, const wchar_t *title, int id, int x, int y, int width, int height, DWORD style=0) {
    HWND h = CreateWindowExW(0,kind,title,WS_VISIBLE | WS_CHILD | style,x,y,width,height,window,
        reinterpret_cast<HMENU>(INT_PTR(id)),GetModuleHandleW(nullptr),nullptr);
    SendMessageW(h,WM_SETFONT,WPARAM(font),TRUE);
    return h;
}
static void controls() {
    auto title = control(L"STATIC",L"TransRoad USA",0,247,22,425,40);
    SendMessageW(title,WM_SETFONT,WPARAM(heading),TRUE);
    control(L"STATIC",text(kFolder),0,247,78,300,26);
    control(L"EDIT",L"",Directory,247,107,351,26,ES_READONLY|ES_AUTOHSCROLL|WS_BORDER);
    control(L"BUTTON",text(kBrowse),Browse,612,102,124,34,WS_TABSTOP);
    control(L"STATIC",L"",Status,247,141,490,28);
    control(L"STATIC",text(kResolution),0,247,185,162,28);
    auto combo = control(L"COMBOBOX",L"",Resolution,409,179,164,190,WS_TABSTOP|CBS_DROPDOWNLIST|WS_VSCROLL);
    for (auto size : {L"1280x720",L"1400x900",L"1600x900",L"1920x1080",L"2560x1440",L"3840x2160"})
        SendMessageW(combo,CB_ADDSTRING,0,LPARAM(size));
    auto chosen = read(L"Resolution",L"1400x900");
    if (SendMessageW(combo,CB_SELECTSTRING,-1,LPARAM(chosen.c_str())) == CB_ERR)
        SendMessageW(combo,CB_SETCURSEL,3,0);
    control(L"BUTTON",text(kFullscreen),Full,584,180,152,28,BS_AUTOCHECKBOX|WS_TABSTOP);
    tick(Full,read(L"Fullscreen") == L"1");
    control(L"STATIC",text(kLanguage),0,247,226,162,28);
    control(L"COMBOBOX",L"",LanguageBox,409,220,327,246,WS_TABSTOP|CBS_DROPDOWNLIST|WS_VSCROLL);
    control(L"BUTTON",text(kDispatcher),Dispatch,247,279,480,26,
        BS_AUTOCHECKBOX|WS_TABSTOP);
    tick(Dispatch,read(L"Dispatcher") == L"1");
    const wstring explanation = wstring(text(kReturnLoads)) + L"\n" + text(kPreparedOnly);
    control(L"STATIC",explanation.c_str(),0,269,304,465,77);
    control(L"BUTTON",text(kSaves),Save,247,390,245,38,WS_TABSTOP);
    control(L"BUTTON",text(kPlay),Start,601,390,135,38,BS_DEFPUSHBUTTON|WS_TABSTOP);
    control(L"STATIC",(wstring(text(kGameVersion)) + L" 1.2.1").c_str(),0,22,380,220,25);
    control(L"STATIC",(wstring(text(kAppVersion)) + L" 1.0.0").c_str(),0,22,408,220,25);
    refresh();
}
static LRESULT CALLBACK handle(HWND h, UINT msg, WPARAM w, LPARAM l) {
    switch (msg) {
        case WM_COMMAND:
            switch (LOWORD(w)) {
                case Browse: choose(); return 0;
                case Start: if (IsWindowEnabled(item(Start))) start(); return 0;
                case Save: {
                    std::error_code err;
                    fs::create_directories(documents,err);
                    if (!err) ShellExecuteW(h,L"open",documents.c_str(),nullptr,nullptr,SW_SHOW);
                    return 0;
                }
            }
            break;
        case WM_CTLCOLORSTATIC:
            SetTextColor(HDC(w),RGB(230,239,250));
            SetBkMode(HDC(w),TRANSPARENT);
            return LRESULT(background);
        case WM_PAINT: {
            PAINTSTRUCT paint;
            HDC dc = BeginPaint(h,&paint);
            {
                Gdiplus::Graphics graphics(dc);
                graphics.SetInterpolationMode(Gdiplus::InterpolationModeHighQualityBicubic);
                graphics.DrawImage(cover.get(),20,22,204,202);
            }
            EndPaint(h,&paint);
            return 0;
        }
        case WM_DESTROY: PostQuitMessage(0); return 0;
    }
    return DefWindowProcW(h,msg,w,l);
}
static int show(HINSTANCE instance) {
    background = CreateSolidBrush(RGB(20,33,49));
    font = CreateFontW(-17,0,0,0,FW_NORMAL,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Segoe UI");
    heading = CreateFontW(-30,0,0,0,FW_BOLD,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Segoe UI");
    WNDCLASSW cls{};
    cls.hInstance=instance;
    cls.lpszClassName=L"TransRoadLauncher";
    cls.lpfnWndProc=handle;
    cls.hbrBackground=background;
    cls.hIcon=LoadIconW(instance,MAKEINTRESOURCEW(1));
    cls.hCursor=LoadCursorW(nullptr,IDC_ARROW);
    if (!RegisterClassW(&cls)) return 2;
    RECT rect{0,0,Width,Height};
    DWORD style=WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
    AdjustWindowRect(&rect,style,FALSE);
    int width=rect.right-rect.left, height=rect.bottom-rect.top;
    window=CreateWindowW(cls.lpszClassName,L"TransRoad USA",style,
        (GetSystemMetrics(SM_CXSCREEN)-width)/2,(GetSystemMetrics(SM_CYSCREEN)-height)/2,
        width,height,nullptr,nullptr,instance,nullptr);
    if (!window) return 2;
    controls();
    ShowWindow(window,SW_SHOW);
    MSG message;
    while (GetMessageW(&message,nullptr,0,0)>0) {
        if (message.message==WM_KEYDOWN && message.wParam==VK_ESCAPE) { DestroyWindow(window); continue; }
        if (!IsDialogMessageW(window,&message)) {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }
    DeleteObject(font);
    DeleteObject(heading);
    DeleteObject(background);
    return 0;
}
static int launch(HINSTANCE instance) {
    const auto host = hostLanguage();
    for (size_t i = 0; i < std::size(catalog); ++i) {
        if (host == catalog[i].locale) localeIndex = i;
    }
    auto local = known(FOLDERID_LocalAppData);
    auto docs = known(FOLDERID_Documents);
    if (local.empty() || docs.empty()) return 2;
    documents = docs / L"TransRoad/Savegames";
    ini = local / L"TransRoad USA Wrapper" / L"Launcher.ini";
    std::error_code error;
    fs::create_directories(ini.parent_path(),error);
    if (error) return 2;
    wchar_t executable[32768];
    const DWORD length = GetModuleFileNameW(instance, executable, 32768);
    if (!length || length >= 32768) return 2;
    const auto adjacent = fs::path(executable).parent_path();
    if (GetFileAttributesW((adjacent / L"TransRoadUSA.exe").c_str()) != INVALID_FILE_ATTRIBUTES)
        folder = adjacent;
    else
        folder = read(L"Folder");
    if (folder.empty()) {
        wchar_t steam[32768];
        DWORD bytes = sizeof(steam);
        if (RegGetValueW(HKEY_CURRENT_USER,L"Software\\Valve\\Steam",L"SteamPath",RRF_RT_REG_SZ,
                nullptr,steam,&bytes)==ERROR_SUCCESS)
            folder = fs::path(steam) / L"steamapps/common/TransRoad USA";
    }
    int count;
    auto args = CommandLineToArgvW(GetCommandLineW(),&count);
    if (!args) return 2;
    bool direct=false, check=false, full=false, dispatch=false, mute=false;
    wstring size=L"1400x900", log, language;
    for (int i=1;i<count;++i) {
        wstring arg=args[i];
        if (arg==L"--verify") check=true;
        else if (arg==L"--play") direct=true;
        else if (arg==L"--fullscreen") full=true;
        else if (arg==L"--dispatcher") dispatch=true;
        else if (arg==L"--mute") mute=true;
        else if (i+1<count && arg==L"--game") folder=args[++i];
        else if (i+1<count && arg==L"--size") size=args[++i];
        else if (i+1<count && arg==L"--log") log=args[++i];
        else if (i+1<count && arg==L"--language") language=args[++i];
        else { LocalFree(args); return 2; }
    }
    LocalFree(args);
    if (check || direct) {
        if (!verify().empty()) return 2;
        if (check) return 0;
        if (!language.empty()) {
            if (!converted) return 2;
            auto selection = chooseLanguage(installedLanguages(), language);
            if (!selection || (language != L"auto" && language != selection->id)) return 2;
        } else {
            language = converted ? read(L"Language", L"auto") : L"auto";
        }
        return play(size,full,dispatch,mute,log,true,language);
    }
    return show(instance);
}
int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,LPWSTR,int) {
    SetProcessDPIAware();
    CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);
    ULONG_PTR token;
    Gdiplus::GdiplusStartupInput input;
    if (Gdiplus::GdiplusStartup(&token,&input,nullptr)!=Gdiplus::Ok) return 2;
    const int result=loadCover() ? launch(instance) : 2;
    cover.reset();
    if (stream) stream->Release();
    Gdiplus::GdiplusShutdown(token);
    CoUninitialize();
    return result;
}
