/* EXE 옆에 놓아 보는 시험용 DLL. 실리면 SCC_PLANT 파일에 제 이름을 적는 것 말고는 아무 일도 하지 않는다. (tests/smoke.ps1 -Planted) */
#include <windows.h>
#include <stdio.h>
#include <string.h>

BOOL WINAPI DllMain(HINSTANCE self, DWORD why, LPVOID reserved)
{
    if (why == DLL_PROCESS_ATTACH) {
        /* getenv 는 프로세스가 시작할 때의 사본을 본다. 켜진 뒤에 바꾼 값까지 보려고 Windows 에 직접 묻는다. */
        char me[MAX_PATH] = "", out[MAX_PATH] = "";
        GetEnvironmentVariableA("SCC_PLANT", out, MAX_PATH);
        GetModuleFileNameA(self, me, MAX_PATH);
        const char *name = strrchr(me, '\\');
        FILE *f = out[0] ? fopen(out, "a") : NULL;
        if (f) { fprintf(f, "%s\n", name ? name + 1 : me); fclose(f); }
    }
    return TRUE;
}
