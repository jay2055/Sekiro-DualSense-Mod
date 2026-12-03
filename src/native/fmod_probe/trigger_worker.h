#pragma once
#include <windows.h>
#include <ole2.h>
#include <shlobj.h>
#include <exdisp.h>
#include <shldisp.h>
#include <shlguid.h>
#include <shobjidl.h>
#include <mutex>
#include <string>
#include <wrl/client.h>

// Use the existing desktop shell to start the helper outside Steam's game
// process tree. Steam Input still handles the game itself.
static HRESULT launch_from_desktop(const std::wstring& helper, const std::wstring& args) {
    using Microsoft::WRL::ComPtr;
    ComPtr<IShellWindows> windows;
    HRESULT hr = CoCreateInstance(__uuidof(ShellWindows), nullptr, CLSCTX_LOCAL_SERVER,
                                  IID_PPV_ARGS(&windows));
    if (FAILED(hr)) return hr;
    VARIANT location{}, root{};
    location.vt = VT_I4;
    location.lVal = CSIDL_DESKTOP;
    long hwnd = 0;
    ComPtr<IDispatch> dispatch;
    hr = windows->FindWindowSW(&location, &root, SWC_DESKTOP, &hwnd, SWFO_NEEDDISPATCH, &dispatch);
    if (hr != S_OK || !dispatch) return E_FAIL;
    ComPtr<IServiceProvider> services;
    ComPtr<IShellBrowser> browser;
    ComPtr<IShellView> view;
    ComPtr<IShellFolderViewDual> folder;
    ComPtr<IShellDispatch2> shell;
    if (FAILED(dispatch.As(&services)) ||
        FAILED(services->QueryService(SID_STopLevelBrowser, IID_PPV_ARGS(&browser))) ||
        FAILED(browser->QueryActiveShellView(&view))) return E_FAIL;
    dispatch.Reset();
    if (FAILED(view->GetItemObject(SVGIO_BACKGROUND, IID_PPV_ARGS(&dispatch))) ||
        FAILED(dispatch.As(&folder))) return E_FAIL;
    dispatch.Reset();
    if (FAILED(folder->get_Application(&dispatch)) || FAILED(dispatch.As(&shell))) return E_FAIL;
    VARIANT arguments{}, show{}, empty{};
    arguments.vt = VT_BSTR;
    arguments.bstrVal = SysAllocString(args.c_str());
    show.vt = VT_I4;
    show.lVal = SW_HIDE;
    BSTR executable = SysAllocString(helper.c_str());
    hr = executable && arguments.bstrVal ? shell->ShellExecute(executable, arguments, empty, empty, show) : E_OUTOFMEMORY;
    SysFreeString(executable);
    VariantClear(&arguments);
    return hr;
}

static DWORD WINAPI launch_trigger_worker(LPVOID) {
    wchar_t path[32768];
    DWORD length = GetModuleFileNameW(nullptr, path, 32768);
    if (!length || length >= 32768) return 1;
    std::wstring game(path, length);
    auto slash = game.find_last_of(L"\\/");
    if (slash == std::wstring::npos || _wcsicmp(game.c_str() + slash + 1, L"sekiro.exe") != 0) return 1;
    std::wstring helper = game.substr(0, slash) + L"\\SekiroDualSense.exe";
    std::wstring args = L"--game-pid " + std::to_wstring(GetCurrentProcessId());
    if (FAILED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED))) return 1;
    HRESULT hr = launch_from_desktop(helper, args);
    CoUninitialize();
    return FAILED(hr) ? 1 : 0;
}

// Called from a normal FMOD call, after the loader finishes process startup.
static void start_trigger_worker() {
    static std::once_flag once;
    std::call_once(once, [] {
        HANDLE thread = CreateThread(nullptr, 0, launch_trigger_worker, nullptr, 0, nullptr);
        if (thread) CloseHandle(thread);
    });
}
