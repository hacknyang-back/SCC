/* EXE 옆에 놓아 보는 시험용 DLL. 실리면 SCC_PLANT 파일에 제 이름을 적는 것 말고는 아무 일도 하지 않는다. (tests/smoke.ps1 -Planted) */
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

BOOL WINAPI DllMain(HINSTANCE self, DWORD why, LPVOID reserved)
{
    if (why == DLL_PROCESS_ATTACH) {
        char me[MAX_PATH] = "";
        GetModuleFileNameA(self, me, MAX_PATH);
        const char *name = strrchr(me, '\\');
        const char *out = getenv("SCC_PLANT");
        FILE *f = out ? fopen(out, "a") : NULL;
        if (f) { fprintf(f, "%s\n", name ? name + 1 : me); fclose(f); }
    }
    return TRUE;
}
