#pragma once
#include <windows.h>
#include <mutex>
#include <string>

// Called from a normal FMOD call, after the loader finishes process startup.
static void start_trigger_worker() {
    static std::once_flag once;
    std::call_once(once, [] {
        wchar_t path[32768];
        DWORD length = GetModuleFileNameW(nullptr, path, 32768);
        if (!length || length >= 32768) return;
        std::wstring game(path, length);
        auto slash = game.find_last_of(L"\\/");
        if (slash == std::wstring::npos || _wcsicmp(game.c_str() + slash + 1, L"sekiro.exe") != 0) return;
        std::wstring directory = game.substr(0, slash);
        std::wstring helper = directory + L"\\SekiroDualSense.exe";
        std::wstring command = L"\"" + helper + L"\" --game-pid " + std::to_wstring(GetCurrentProcessId());
        STARTUPINFOW startup{};
        startup.cb = sizeof(startup);
        PROCESS_INFORMATION process{};
        if (CreateProcessW(helper.c_str(), command.data(), nullptr, nullptr, FALSE,
                           CREATE_NO_WINDOW, nullptr, directory.c_str(), &startup, &process)) {
            CloseHandle(process.hThread);
            CloseHandle(process.hProcess);
        }
    });
}
