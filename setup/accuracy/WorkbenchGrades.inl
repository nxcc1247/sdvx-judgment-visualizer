// Adapter for the reported ticks of the pinned sdvx_accuracy source build.
// Called under the provider's existing per-song lock. No game pointers are exported.
namespace workbench {
// Referee results often share pages. Reuse successful checks only within a
// single locked traversal, and require the entire requested span to fit.
struct ReadableRanges {
    struct Range { uintptr_t first = 0, end = 0; };
    Range recent[16]{};
    unsigned used = 0, next = 0;
    bool operator()(const void* ptr, size_t bytes) {
        const uintptr_t address = reinterpret_cast<uintptr_t>(ptr);
        for (unsigned i = 0; i < used; ++i) {
            const Range& range = recent[i];
            if (address >= range.first && address < range.end && bytes <= range.end - address)
                return true;
        }
        MEMORY_BASIC_INFORMATION info{};
        if (!is_readable(ptr, bytes, &info)) return false;
        const uintptr_t first = reinterpret_cast<uintptr_t>(info.BaseAddress), end = first + info.RegionSize;
        for (unsigned i = 0; i < used; ++i) {
            if (recent[i].end == end) {
                recent[i].first = std::min(recent[i].first, first);
                return true;
            }
        }
        recent[next] = {first, end};
        if (used < 16) ++used;
        next = (next + 1) % 16;
        return true;
    }
};

static constexpr DWORD capacity = 2 * 1024 * 1024;
static HANDLE mapping = nullptr;
static unsigned char* buffer = nullptr;
static LONGLONG stage = 0, clock_stamp = 0;
static float clock_time = 0;
static unsigned published = 0;

static LONGLONG stamp() {
    LARGE_INTEGER value{};
    QueryPerformanceCounter(&value);
    return value.QuadPart;
}
static void begin() {
    stage = stamp();
    clock_stamp = 0;
    clock_time = 0;
    published = 0;
}
static void clock(float seconds) {
    if (seconds > clock_time) {
        clock_time = seconds;
        clock_stamp = stamp();
    }
}
template<class T> static void put(unsigned char*& p, T value) {
    memcpy(p, &value, sizeof(value));
    p += sizeof(value);
}
static void publish() {
    const auto& ticks = g_state.ticks;
    const auto& path = g_state.vox.virtual_path;
    const unsigned judged = g_state.stats.judged_ticks;
    if (!stage || !clock_stamp || !judged || published == judged || path.empty() ||
        path.size() > 4096 || ticks.size() > 65536) return;
    if (!mapping) {
        wchar_t name[96];
        swprintf(name, 96, L"Local\\VoltexStudio.Judgments.1.%lu", GetCurrentProcessId());
        mapping = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, capacity, name);
        if (mapping) buffer = static_cast<unsigned char*>(MapViewOfFile(mapping, FILE_MAP_WRITE, 0, 0, capacity));
    }
    if (!buffer) return;
    auto seq = reinterpret_cast<volatile LONG*>(buffer);
    InterlockedIncrement(seq);
    unsigned char* p = buffer + 4;
    put(p, uint32_t(0x314a5356));
    put(p, stage); put(p, clock_stamp); put(p, clock_time);
    put(p, uint32_t(path.size())); put(p, uint32_t(ticks.size()));
    memcpy(p, path.data(), path.size()); p += path.size();
    for (const auto& t : ticks) {
        put(p, uint8_t(t.unified_lane())); put(p, uint8_t(t.is_chip()));
        put(p, uint8_t(t.grade)); put(p, uint8_t(0));
        put(p, t.target_time); put(p, t.judge_time); put(p, t.delta_ms);
    }
    InterlockedIncrement(seq);
    published = judged;
}
}
