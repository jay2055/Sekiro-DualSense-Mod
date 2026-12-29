#pragma once
#include <windows.h>
#include <ole2.h>
#include <shlobj.h>
#include <exdisp.h>
#include <shldisp.h>
#include <shlguid.h>
#include <shobjidl.h>
#include <atomic>
#include <string>
#include <wrl/client.h>

static void logf(const char* fmt, ...);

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

static bool worker_running(const std::wstring& name) {
    // Check presence only. Holding the worker's mutex open would prevent a replacement.
    HANDLE instance = OpenMutexW(SYNCHRONIZE, FALSE, name.c_str());
    if (!instance) return GetLastError() == ERROR_ACCESS_DENIED;
    CloseHandle(instance);
    return true;
}

static DWORD WINAPI monitor_trigger_worker(LPVOID) {
    wchar_t path[32768];
    DWORD length = GetModuleFileNameW(nullptr, path, 32768);
    if (!length || length >= 32768) return 1;
    std::wstring game(path, length);
    auto slash = game.find_last_of(L"\\/");
    if (slash == std::wstring::npos || _wcsicmp(game.c_str() + slash + 1, L"sekiro.exe") != 0) return 1;
    std::wstring helper = game.substr(0, slash) + L"\\SekiroDualSense.exe";
    std::wstring pid = std::to_wstring(GetCurrentProcessId());
    std::wstring args = L"--game-pid " + pid;
    std::wstring instance = L"Local\\SekiroDualSense-" + pid;
    unsigned attempts = 0;
    bool attached = false;
    // Lifetime is the enclosing game process. Don't do COM work on the FMOD thread.
    for (;;) {
        if (worker_running(instance)) {
            if (!attached) logf("TRIGGER: attached to PID %lu", GetCurrentProcessId());
            attached = true;
            attempts = 0;
            Sleep(1500);
            continue;
        }
        if (attached) logf("TRIGGER: helper exited, restarting");
        attached = false;
        if (GetFileAttributesW(helper.c_str()) == INVALID_FILE_ATTRIBUTES) {
            logf("TRIGGER: helper missing, error=%lu", GetLastError());
            Sleep(30000);
            continue;
        }
        // Steam Input can hide the physical USB pad from children of the game.
        // Retry via the desktop and confirm that the worker has actually started.
        HRESULT hr = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
        if (SUCCEEDED(hr)) {
            hr = launch_from_desktop(helper, args);
            CoUninitialize();
        }
        logf("TRIGGER: desktop launch attempt=%u hr=0x%08lx", ++attempts, (unsigned long)hr);
        if (hr == S_FALSE || hr == HRESULT_FROM_WIN32(ERROR_CANCELLED)) {
            logf("TRIGGER: desktop launch cancelled, waiting for manual start");
            while (!worker_running(instance)) Sleep(1500);
        } else {
            Sleep(attempts < 3 ? 2500 : 30000);
        }
    }
}

// Called from a normal FMOD call, after the loader finishes process startup.
static void start_trigger_worker() {
    static std::atomic<bool> started{false};
    if (started.load(std::memory_order_relaxed) || started.exchange(true)) return;
    HANDLE thread = CreateThread(nullptr, 0, monitor_trigger_worker, nullptr, 0, nullptr);
    if (thread) CloseHandle(thread);
    else {
        logf("TRIGGER: thread creation failed, error=%lu", GetLastError());
        started.store(false);
    }
}
