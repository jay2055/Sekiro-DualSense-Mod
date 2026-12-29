// 细腻触觉/音频输出：WASAPI 渲染。两种目标：
//   ① DualSense（>=4 声道）：独占模式、设备真实格式(16-bit)、写 ch3/4 触觉音圈。
//   ② 虚拟声卡 CABLE（2 声道）：共享模式、float、写两声道 —— 喂给 DSX 的 Audio-to-Haptics。
// 目标由桌面 haptic_target.txt 决定：内容是端点 ID("{...}.{...}")→按 ID 取；否则当名字子串匹配。
// 渲染线程通过 haptic_pull_audio() 拉左右两路触觉波形。
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <functiondiscoverykeys_devpkey.h>
#include <ksmedia.h>
#include <avrt.h>
#include <atomic>
#include <vector>
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "haptic_out.h"
#ifdef HAPTIC_PREVIEW
#include "feedback_panel.h"
#endif

static const PROPERTYKEY PK_DevFmt = { {0xf19f064d,0x082c,0x4e27,{0xbc,0x73,0x68,0x82,0xa1,0xbb,0x8e,0x4c}}, 0 };
static const double PI = 3.14159265358979;

static const float HAP_GAIN  = 1.6f;     // 输出端只做温和放大，主要手感由 DLL 内的触觉整形决定
static const float HAP_LP_HZ = 1200.0f;  // 保留更多瞬态纹理，减少低频拖尾感；0=不低通

#ifdef HAPTIC_PREVIEW
static void hlog(const char*, ...) {}
#else
static volatile bool g_started = false;
static FILE* g_hlog = nullptr;
static void hlog(const char* fmt, ...) {
    if (!g_hlog) return; va_list a; va_start(a, fmt); vfprintf(g_hlog, fmt, a); va_end(a);
    fputc('\n', g_hlog); fflush(g_hlog);
}
#endif

// 读输出目标配置：默认 "DualSense"
static void get_target(char* out, int cap) {
    strncpy_s(out, cap, "DualSense", _TRUNCATE);
    char path[MAX_PATH]; char* up = nullptr; size_t n = 0;
    if (_dupenv_s(&up, &n, "USERPROFILE") == 0 && up) {
        _snprintf_s(path, sizeof(path), _TRUNCATE, "%s\\Desktop\\haptic_target.txt", up); free(up);
        FILE* f = nullptr; fopen_s(&f, path, "r");
        if (f) { char b[256] = ""; if (fgets(b, sizeof(b), f)) {
            int s = 0; while (b[s]==' '||b[s]=='\t') s++;
            int e = (int)strlen(b); while (e>s && (b[e-1]=='\n'||b[e-1]=='\r'||b[e-1]==' '||b[e-1]=='\t')) e--;
            b[e]=0; if (e>s) strncpy_s(out, cap, b+s, _TRUNCATE); } fclose(f); }
    }
}

// 定位目标设备：ID（以 '{' 开头）→GetDevice；否则名字子串→枚举匹配
static IMMDevice* find_target(IMMDeviceEnumerator* en, bool* outIsCable) {
    char target[256]; get_target(target, sizeof(target));
    hlog("target = \"%s\"", target);
    *outIsCable = (strstr(target, "CABLE") != nullptr) || (strstr(target, "Cable") != nullptr);
    if (target[0] == '{') {
        wchar_t id[300]; MultiByteToWideChar(CP_UTF8, 0, target, -1, id, 300);
        IMMDevice* d = nullptr;
        if (SUCCEEDED(en->GetDevice(id, &d)) && d) { hlog("GetDevice by ID ok"); return d; }
        hlog("GetDevice by ID 失败"); return nullptr;
    }
    IMMDeviceCollection* col = nullptr;
    if (FAILED(en->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, &col))) return nullptr;
    UINT n = 0; col->GetCount(&n); IMMDevice* found = nullptr;
    for (UINT i = 0; i < n && !found; ++i) {
        IMMDevice* d = nullptr; if (FAILED(col->Item(i, &d))) continue;
        IPropertyStore* ps = nullptr;
        if (FAILED(d->OpenPropertyStore(STGM_READ, &ps))) { d->Release(); continue; }
        PROPVARIANT nm; PropVariantInit(&nm); ps->GetValue(PKEY_Device_FriendlyName, &nm);
        char nb[512]=""; if(nm.vt==VT_LPWSTR) WideCharToMultiByte(CP_UTF8,0,nm.pwszVal,-1,nb,sizeof(nb),0,0);
        if (strstr(nb, target)) { found = d; d->AddRef(); hlog("found: %s", nb); }
        PropVariantClear(&nm); ps->Release(); d->Release();
    }
    col->Release(); return found;
}

// Each reconnect owns a complete WASAPI session, including early-return paths.
struct AudioSession {
    IMMDevice* dev = nullptr;
    IAudioClient* ac = nullptr;
    IAudioRenderClient* rc = nullptr;
    IPropertyStore* ps = nullptr;
    WAVEFORMATEX* format = nullptr;
    PROPVARIANT df{};
    HANDLE evt = nullptr;
    ~AudioSession() {
        if (rc) rc->Release();
        if (ac) ac->Release();
        if (evt) CloseHandle(evt);
        if (ps) ps->Release();
        if (dev) dev->Release();
        CoTaskMemFree(format);
        PropVariantClear(&df);
    }
};

#ifdef HAPTIC_PREVIEW
static DWORD render_session(IMMDeviceEnumerator* en, FeedbackPreview& preview) {
#else
static DWORD render_session(IMMDeviceEnumerator* en) {
#endif
    AudioSession session;
    bool isCable = false;
    auto& dev = session.dev;
    dev = find_target(en, &isCable);
    if (!dev) return 1;
    auto& ac = session.ac;
    if (FAILED(dev->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, (void**)&ac))) { hlog("Activate fail"); return 1; }

    // 读真实格式，判断声道数 → 决定模式
    auto& ps = session.ps;
    auto& df = session.df;
    if (FAILED(dev->OpenPropertyStore(STGM_READ, &ps)) || FAILED(ps->GetValue(PK_DevFmt, &df))) return 1;
    int devCh = 2;
    if (df.vt==VT_BLOB && df.blob.cbSize>=sizeof(WAVEFORMATEX)) devCh = ((WAVEFORMATEX*)df.blob.pBlobData)->nChannels;

    bool exclusive = (devCh >= 4) && !isCable;   // DualSense 走独占；CABLE 走共享
#ifdef HAPTIC_PREVIEW
    if (!exclusive || devCh != 4) return 1;
    const auto* deviceFormat = reinterpret_cast<const WAVEFORMATEX*>(df.blob.pBlobData);
    if (deviceFormat->nSamplesPerSec != 48000 || deviceFormat->wBitsPerSample != 16 ||
        deviceFormat->nBlockAlign != 8) return 1;
    PROPVARIANT name{};
    bool dualSense = SUCCEEDED(ps->GetValue(PKEY_Device_FriendlyName, &name)) &&
        name.vt == VT_LPWSTR && name.pwszVal && wcsstr(name.pwszVal, L"DualSense");
    PropVariantClear(&name);
    if (!dualSense) return 1;
#endif
    auto& pfmt = session.format;
    bool isFloat = false;
    HRESULT hr;
    REFERENCE_TIME defP=0, minP=0; ac->GetDevicePeriod(&defP,&minP);

    if (exclusive) {
        pfmt = (WAVEFORMATEX*)CoTaskMemAlloc(df.blob.cbSize);
        if (!pfmt) return 1;
        memcpy(pfmt, df.blob.pBlobData, df.blob.cbSize);
        REFERENCE_TIME dur = defP;
        hr = ac->Initialize(AUDCLNT_SHAREMODE_EXCLUSIVE, AUDCLNT_STREAMFLAGS_EVENTCALLBACK, dur, dur, pfmt, nullptr);
        if (hr == AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED) {
            UINT32 fr=0; ac->GetBufferSize(&fr); dur=(REFERENCE_TIME)(10000.0*1000/pfmt->nSamplesPerSec*fr+0.5);
            ac->Release(); ac = nullptr;
            if (FAILED(dev->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,(void**)&ac))) return 1;
            hr = ac->Initialize(AUDCLNT_SHAREMODE_EXCLUSIVE, AUDCLNT_STREAMFLAGS_EVENTCALLBACK, dur, dur, pfmt, nullptr);
        }
    } else {
        if (FAILED(ac->GetMixFormat(&pfmt))) return 1;
        isFloat = (pfmt->wBitsPerSample == 32);
        hr = ac->Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_EVENTCALLBACK, 0, 0, pfmt, nullptr);
    }
    if (FAILED(hr)) { hlog("Initialize fail 0x%08lx (exclusive=%d)", (unsigned long)hr, (int)exclusive); return 1; }

    const int CH = pfmt->nChannels, BITS = pfmt->wBitsPerSample;
    if ((!isFloat && BITS != 16) || !pfmt->nSamplesPerSec) return 1;
    HANDLE evt = session.evt = CreateEvent(nullptr, FALSE, FALSE, nullptr);
    if (!evt || FAILED(ac->SetEventHandle(evt))) return 1;
    UINT32 bufFrames=0;
    if (FAILED(ac->GetBufferSize(&bufFrames)) || !bufFrames || bufFrames > 192000) return 1;
    auto& rc = session.rc;
    if (FAILED(ac->GetService(__uuidof(IAudioRenderClient),(void**)&rc))) { hlog("GetService fail"); return 1; }
    std::vector<float> hapL(bufFrames), hapR(bufFrames);
    BYTE* p=nullptr; if (SUCCEEDED(rc->GetBuffer(bufFrames,&p))) rc->ReleaseBuffer(bufFrames, AUDCLNT_BUFFERFLAGS_SILENT);
    if (FAILED(ac->Start())) return 1;
#ifndef HAPTIC_PREVIEW
    haptic_session_ready();
#endif
    DWORD taskIdx=0; HANDLE mm = AvSetMmThreadCharacteristicsW(L"Pro Audio",&taskIdx);
    hlog("started: exclusive=%d CH=%d bits=%d float=%d bufFrames=%u", (int)exclusive, CH, BITS, (int)isFloat, bufFrames);

    float lpK = (HAP_LP_HZ>0) ? (1.0f - expf(-2.0f*(float)PI*HAP_LP_HZ/pfmt->nSamplesPerSec)) : 1.0f;
    float lpL = 0, lpR = 0;

#ifdef HAPTIC_PREVIEW
    int silentBuffers = 0;
    while (silentBuffers < 2) {
#else
    while (g_started) {
#endif
        if (WaitForSingleObject(evt, 2000) != WAIT_OBJECT_0) break;
        UINT32 pad=0;
        if (!exclusive && (FAILED(ac->GetCurrentPadding(&pad)) || pad > bufFrames)) break;
        UINT32 avail = bufFrames - pad; if (!avail) continue;
        if (FAILED(rc->GetBuffer(avail,&p))) break;
#ifdef HAPTIC_PREVIEW
        memset(hapL.data(), 0, sizeof(float) * avail);
        memset(hapR.data(), 0, sizeof(float) * avail);
        bool got = preview.mix(hapL.data(), hapR.data(), (int)avail);
#else
        int got = haptic_pull_audio(hapL.data(), hapR.data(), (int)avail);
#endif
        for (UINT32 i=0;i<avail;i++) {
            float xL = got ? hapL[i] : 0.0f;
            float xR = got ? hapR[i] : 0.0f;
            lpL += (xL - lpL)*lpK;                       // 低通
            lpR += (xR - lpR)*lpK;
            float yL = lpL * HAP_GAIN; if (yL>1) yL=1; if (yL<-1) yL=-1;
            float yR = lpR * HAP_GAIN; if (yR>1) yR=1; if (yR<-1) yR=-1;
            for (int c=0;c<CH;c++) {
                bool hapCh = (CH>=4) ? (c==2||c==3) : true;   // 4声道→ch3/4；否则两声道都写
                float s = 0.0f;
                if (hapCh) s = (CH>=4) ? (c==2 ? yL : yR) : (c==0 ? yL : yR);
                if (isFloat) ((float*)p)[i*CH+c] = s;
                else         ((short*)p)[i*CH+c] = (short)(s*32767.0f);
            }
        }
        if (FAILED(rc->ReleaseBuffer(avail, 0))) break;
#ifdef HAPTIC_PREVIEW
        if (!got) ++silentBuffers;
#endif
    }
#ifndef HAPTIC_PREVIEW
    haptic_session_lost();
#endif
    ac->Stop(); if (mm) AvRevertMmThreadCharacteristics(mm);
#ifdef HAPTIC_PREVIEW
    return silentBuffers == 2 ? 0 : 1;
#else
    return 0;
#endif
}

#ifdef HAPTIC_PREVIEW
extern "C" __declspec(dllexport) int PlayPreview(int cue, int percent) {
    if (cue < 0 || cue == LightningEnd || cue > 9 || percent < 0 || percent > 100) return 2;
    if (!percent) return 0;
    HRESULT apartment = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(apartment) && apartment != RPC_E_CHANGED_MODE) return 1;
    int result = 1;
    IMMDeviceEnumerator* en = nullptr;
    if (SUCCEEDED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL,
            __uuidof(IMMDeviceEnumerator), reinterpret_cast<void**>(&en)))) {
        try {
            FeedbackPreview preview;
            preview.start(cue, percent / 100.0f);
            result = render_session(en, preview);
        } catch (...) {
            // Never propagate a native allocation failure across the P/Invoke boundary.
            result = 1;
        }
        en->Release();
    }
    if (SUCCEEDED(apartment)) CoUninitialize();
    return result;
}
#else
static DWORD WINAPI render_thread(LPVOID) {
    if (FAILED(CoInitializeEx(nullptr, COINIT_MULTITHREADED))) return 1;
    IMMDeviceEnumerator* en = nullptr;
    if (SUCCEEDED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, __uuidof(IMMDeviceEnumerator), (void**)&en))) {
        unsigned retryMs = 250;
        while (g_started) {
            if (render_session(en) == 0) retryMs = 250;
            Sleep(retryMs);
            if (retryMs < 1000) retryMs *= 2;
        }
        en->Release();
    }
    CoUninitialize();
    return 0;
}

extern "C" void haptic_out_start() {
    if (g_started) return; g_started = true;
    char path[MAX_PATH]="haptic_out_log.txt"; char* up=nullptr; size_t n=0;   // 调试日志放 %TEMP%，不脏桌面
    if (_dupenv_s(&up,&n,"TEMP")==0 && up) { _snprintf_s(path,sizeof(path),_TRUNCATE,"%s\\haptic_out_log.txt",up); free(up); }
    fopen_s(&g_hlog, path, "w"); hlog("=== haptic_out start ===");
    HANDLE thread = CreateThread(nullptr, 0, render_thread, nullptr, 0, nullptr);
    if (thread) CloseHandle(thread);
}
#endif
