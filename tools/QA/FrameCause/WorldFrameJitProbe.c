/* An opt-in diagnostic for Windows x64 Mono Players. The hooks only observe the
   thread which starts the probe. The release Player and its assets stay independent. */
typedef long long Tick;
typedef unsigned long Dword;
typedef unsigned short Wide;
typedef void *Ptr;

__declspec(dllimport) Ptr GetModuleHandleW(const Wide *);
__declspec(dllimport) int GetModuleHandleExW(Dword, const Wide *, Ptr *);
__declspec(dllimport) Ptr GetProcAddress(Ptr, const char *);
__declspec(dllimport) Dword GetCurrentThreadId(void);
__declspec(dllimport) int QueryPerformanceCounter(Tick *);
__declspec(dllimport) int QueryPerformanceFrequency(Tick *);
__declspec(dllimport) Ptr _wfopen(const Wide *, const Wide *);
__declspec(dllimport) int fprintf(Ptr, const char *, ...);
__declspec(dllimport) int fclose(Ptr);

typedef void (*BeginCallback)(Ptr, Ptr);
typedef void (*DoneCallback)(Ptr, Ptr, Ptr);
typedef void (*SetBegin)(Ptr, BeginCallback);
typedef void (*SetDone)(Ptr, DoneCallback);
typedef Ptr (*CreateProfiler)(Ptr);
typedef const char *(*Name)(Ptr);
typedef Ptr (*GetClass)(Ptr);
typedef unsigned int (*GetToken)(Ptr);

enum { MaxDepth = 128, MaxEvents = 65536, NameLength = 256 };
typedef struct {
    Ptr method;
    Tick start, children;
} ActiveCompile;
typedef struct {
    Tick start, end, self;
    unsigned int token;
    int failed;
    char name[NameLength];
} CompiledMethod;

static ActiveCompile active[MaxDepth];
static CompiledMethod events[MaxEvents];
static int depth, completed, invalid, started;
static Tick elapsed;
static Dword owner;
static Name methodName, className, classNamespace;
static GetClass methodClass;
static GetToken methodToken;

static char *append(char *out, char *limit, const char *text)
{
    while (text && *text && out < limit) {
        char c = *text++;
        *out++ = c == '\n' || c == '\r' || c == '\t' ? ' ' : c;
    }
    return out;
}

static void onBegin(Ptr profiler, Ptr method)
{
    ActiveCompile *entry;
    (void)profiler;
    if (GetCurrentThreadId() != owner || invalid) return;
    if (depth == MaxDepth) { invalid = 1; return; }
    entry = &active[depth++];
    entry->method = method;
    entry->children = 0;
    QueryPerformanceCounter(&entry->start);
}

static void onEnd(Ptr method, int failed)
{
    ActiveCompile *entry;
    Tick end, duration, afterCapture;
    if (GetCurrentThreadId() != owner || invalid || !depth) return;
    entry = &active[depth - 1];
    /* Mono can also send done for an alias or an already compiled method. */
    if (entry->method != method) return;
    QueryPerformanceCounter(&end);
    duration = end - entry->start;
    --depth;
    if (completed < MaxEvents) {
        CompiledMethod *event = &events[completed];
        char *cursor = event->name;
        char *limit = cursor + NameLength - 1;
        Ptr klass = methodClass(method);
        event->start = entry->start;
        event->end = end;
        event->self = duration - entry->children;
        event->failed = failed;
        event->token = methodToken(method);
        /* Metadata can disappear before the dump, especially for dynamic methods.
           These accessors return existing strings. Keep a bounded copy, without
           formatting names, allocating memory, or retaining any runtime pointers. */
        if (klass) {
            const char *ns = classNamespace(klass);
            if (ns && *ns) {
                cursor = append(cursor, limit, ns);
                cursor = append(cursor, limit, ".");
            }
            cursor = append(cursor, limit, className(klass));
            cursor = append(cursor, limit, "::");
        }
        cursor = append(cursor, limit, methodName(method));
        *cursor = 0;
    }
    ++completed;
    if (depth) {
        QueryPerformanceCounter(&afterCapture);
        active[depth - 1].children += afterCapture - entry->start;
    }
    elapsed += duration - entry->children;
}

static void onDone(Ptr profiler, Ptr method, Ptr info)
{
    (void)profiler; (void)info;
    onEnd(method, 0);
}
static void onFailed(Ptr profiler, Ptr method)
{
    (void)profiler;
    onEnd(method, 1);
}

__declspec(dllexport) int WorldFrameJitStart(void)
{
    Ptr mono, handle, pinned;
    CreateProfiler create;
    SetBegin setBegin, setFailed;
    SetDone setDone;
    if (started) return GetCurrentThreadId() == owner && !invalid;
    mono = GetModuleHandleW(L"mono-2.0-bdwgc.dll");
    if (!mono) return 0;
    create = (CreateProfiler)GetProcAddress(mono, "mono_profiler_create");
    setBegin = (SetBegin)GetProcAddress(mono, "mono_profiler_set_jit_begin_callback");
    setFailed = (SetBegin)GetProcAddress(mono, "mono_profiler_set_jit_failed_callback");
    setDone = (SetDone)GetProcAddress(mono, "mono_profiler_set_jit_done_callback");
    methodClass = (GetClass)GetProcAddress(mono, "mono_method_get_class");
    methodName = (Name)GetProcAddress(mono, "mono_method_get_name");
    methodToken = (GetToken)GetProcAddress(mono, "mono_method_get_token");
    className = (Name)GetProcAddress(mono, "mono_class_get_name");
    classNamespace = (Name)GetProcAddress(mono, "mono_class_get_namespace");
    if (!create || !setBegin || !setDone || !setFailed || !methodClass ||
        !methodName || !methodToken || !className || !classNamespace) return 0;
    /* Pin the DLL while Mono owns callbacks, including during Player shutdown. */
    if (!GetModuleHandleExW(5, (const Wide *)&WorldFrameJitStart, &pinned)) return 0;
    handle = create(0);
    if (!handle) return 0;
    owner = GetCurrentThreadId();
    setDone(handle, onDone);
    setFailed(handle, onFailed);
    setBegin(handle, onBegin);
    started = 1;
    return 1;
}

__declspec(dllexport) int WorldFrameJitRead(Tick *ticks, int *count)
{
    if (!started || invalid || depth || GetCurrentThreadId() != owner || !ticks || !count) return 0;
    *ticks = elapsed;
    *count = completed;
    return 1;
}

__declspec(dllexport) int WorldFrameJitDump(const Wide *path)
{
    Ptr file;
    int i, ok;
    Tick hz;
    if (!started || invalid || depth || GetCurrentThreadId() != owner || !path) return 0;
    file = _wfopen(path, L"wb");
    if (!file) return 0;
    QueryPerformanceFrequency(&hz);
    ok = fprintf(file, "completionIndex\tstartQpc\tendQpc\tselfQpc\tqpcFrequency\tfailed\tmetadataToken\tmethod\n") >= 0;
    for (i = 0; ok && i < completed && i < MaxEvents; ++i) {
        const CompiledMethod *event = &events[i];
        ok = fprintf(file, "%d\t%I64d\t%I64d\t%I64d\t%I64d\t%d\t%08x\t%s\n",
            i + 1, event->start, event->end, event->self, hz, event->failed, event->token, event->name) >= 0;
    }
    if (fclose(file) != 0) ok = 0;
    return ok && completed <= MaxEvents;
}
