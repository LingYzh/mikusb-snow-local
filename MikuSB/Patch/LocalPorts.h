#pragma once
#include <windows.h>

// Read only the launcher's per-process port numbers, never machine settings or a stale file.
namespace LocalPorts {
    inline unsigned short Read(const wchar_t* name, unsigned short fallback) {
        wchar_t text[6] = {};
        const DWORD length = GetEnvironmentVariableW(name, text, 6);
        if (length == 0 || length >= 6) return fallback;
        unsigned int value = 0;
        for (DWORD i = 0; i < length; ++i) {
            if (text[i] < L'0' || text[i] > L'9') return fallback;
            value = value * 10 + (text[i] - L'0');
        }
        return value >= 1024 && value <= 65535 ? static_cast<unsigned short>(value) : fallback;
    }

    static const unsigned short Game = Read(L"SNOW_LOCAL_GAME_PORT", 24130);
    static const unsigned short Login = Read(L"SNOW_LOCAL_LOGIN_PORT", 31443);
    static const unsigned short Http = Read(L"SNOW_LOCAL_HTTP_PORT", 21500);
    static const unsigned short Proxy = Read(L"SNOW_LOCAL_PROXY_PORT", 18888);
}
