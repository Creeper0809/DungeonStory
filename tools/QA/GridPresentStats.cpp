#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <d3d11.h>
#include <dxgi.h>
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D11.h"

// Read-only QA measurements, sampled before this render event's frame is presented.
struct NativeStats {
    LONG64 sampleQpc, syncQpc;
    UINT presentCount, presentRefreshCount, syncRefreshCount, lastPresentCount, syncInterval;
    HRESULT hr;
    INT fullscreen;
};
static_assert(sizeof(NativeStats) == 48, "C# sequential x64 ABI");

struct NativeOutput {
    LONG64 sampleQpc;
    HRESULT descHr, outputHr;
    UINT width, height, refreshNumerator, refreshDenominator, swapEffect;
    INT attached;
    WCHAR name[32];
};
static_assert(sizeof(NativeOutput) == 104, "C# sequential x64 ABI");

static SRWLOCK lifecycle = SRWLOCK_INIT, publication = SRWLOCK_INIT;
static IUnityInterfaces* interfaces;
static NativeStats latest;
static NativeOutput output;
static bool published, outputPublished;

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* registry) {
    AcquireSRWLockExclusive(&lifecycle);
    interfaces = registry;
    ReleaseSRWLockExclusive(&lifecycle);
}
extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload() {
    AcquireSRWLockExclusive(&lifecycle);
    interfaces = nullptr;
    AcquireSRWLockExclusive(&publication);
    published = outputPublished = false;
    ReleaseSRWLockExclusive(&publication);
    ReleaseSRWLockExclusive(&lifecycle);
}

static NativeOutput GetOutput(IDXGISwapChain* chain, LONG64 time) {
    NativeOutput result = {};
    result.sampleQpc = time;
    result.attached = -1;
    DXGI_SWAP_CHAIN_DESC desc = {};
    result.descHr = chain->GetDesc(&desc);
    if (SUCCEEDED(result.descHr)) {
        result.width = desc.BufferDesc.Width;
        result.height = desc.BufferDesc.Height;
        result.refreshNumerator = desc.BufferDesc.RefreshRate.Numerator;
        result.refreshDenominator = desc.BufferDesc.RefreshRate.Denominator;
        result.swapEffect = desc.SwapEffect;
    }
    IDXGIOutput* owner = nullptr;
    result.outputHr = chain->GetContainingOutput(&owner);
    if (SUCCEEDED(result.outputHr) && owner) {
        DXGI_OUTPUT_DESC display = {};
        result.outputHr = owner->GetDesc(&display);
        if (SUCCEEDED(result.outputHr)) {
            result.attached = display.AttachedToDesktop ? 1 : 0;
            for (int i = 0; i < 31 && display.DeviceName[i]; ++i) result.name[i] = display.DeviceName[i];
        }
    }
    if (owner) owner->Release();
    return result;
}

static void UNITY_INTERFACE_API OnRenderEvent(int eventId) {
    if (eventId != 1 && eventId != 2) return;
    NativeStats record = {};
    record.hr = E_PENDING;
    record.fullscreen = -1;
    record.lastPresentCount = record.syncInterval = UINT_MAX;
    NativeOutput display = {};
    bool readDisplay = false;
    AcquireSRWLockShared(&lifecycle);
    auto graphics = interfaces ? interfaces->Get<IUnityGraphics>() : nullptr;
    auto api = graphics && graphics->GetRenderer() == kUnityGfxRendererD3D11 ? interfaces->Get<IUnityGraphicsD3D11>() : nullptr;
    auto chain = api ? api->GetSwapChain() : nullptr;
    LARGE_INTEGER now = {};
    QueryPerformanceCounter(&now);
    record.sampleQpc = now.QuadPart;
    if (chain) {
        DXGI_FRAME_STATISTICS stats = {};
        record.hr = chain->GetFrameStatistics(&stats);
        if (SUCCEEDED(record.hr)) {
            record.syncQpc = stats.SyncQPCTime.QuadPart;
            record.presentCount = stats.PresentCount;
            record.presentRefreshCount = stats.PresentRefreshCount;
            record.syncRefreshCount = stats.SyncRefreshCount;
        }
        UINT count = 0;
        if (SUCCEEDED(chain->GetLastPresentCount(&count))) record.lastPresentCount = count;
        record.syncInterval = api->GetSyncInterval();
        BOOL fullscreen = FALSE;
        if (SUCCEEDED(chain->GetFullscreenState(&fullscreen, nullptr))) record.fullscreen = fullscreen ? 1 : 0;
        // Output metadata is optional and relatively expensive. Refresh on the first sample,
        // or on event 2 if the caller wishes to observe a later change of output.
        AcquireSRWLockShared(&publication);
        readDisplay = !outputPublished || eventId == 2;
        ReleaseSRWLockShared(&publication);
        if (readDisplay) display = GetOutput(chain, record.sampleQpc);
    } else if (interfaces) {
        record.hr = DXGI_ERROR_NOT_CURRENTLY_AVAILABLE;
    }
    AcquireSRWLockExclusive(&publication);
    latest = record;
    published = true;
    if (readDisplay) { output = display; outputPublished = true; }
    ReleaseSRWLockExclusive(&publication);
    ReleaseSRWLockShared(&lifecycle);
}

#define QA_EXPORT extern "C" __declspec(dllexport)
QA_EXPORT UnityRenderingEvent __cdecl GetRenderEvent() { return OnRenderEvent; }
QA_EXPORT int __cdecl GetUnityLoadState() {
    AcquireSRWLockShared(&lifecycle);
    bool loaded = interfaces != nullptr;
    ReleaseSRWLockShared(&lifecycle);
    return loaded ? 1 : 0;
}
QA_EXPORT int __cdecl ReadStats(NativeStats* result) {
    if (!result) return 0;
    AcquireSRWLockShared(&publication);
    bool ready = published;
    if (ready) *result = latest;
    ReleaseSRWLockShared(&publication);
    return ready ? 1 : 0;
}
QA_EXPORT int __cdecl ReadOutput(NativeOutput* result) {
    if (!result) return 0;
    AcquireSRWLockShared(&publication);
    bool ready = outputPublished;
    if (ready) *result = output;
    ReleaseSRWLockShared(&publication);
    return ready ? 1 : 0;
}
