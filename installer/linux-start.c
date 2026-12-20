/* The part of the Linux installer that file managers can open. They run programs on Enter or a double click,
   but open scripts in a text editor. It unpacks the script stored at its own end and runs it. */
#include <unistd.h>

static const char run[] =
    "n=$(LC_ALL=C grep -a -n -x -m 1 __SCRIPT__ \"$0\" | cut -d: -f1); s=$(mktemp) || exit 1; "
    "tail -n +$((n + 1)) \"$0\" > \"$s\"; export HBE_SELF=\"$0\"; exec bash \"$s\" \"$@\"";

int main(int argc, char **argv)
{
    static char self[4097];
    static char *args[16] = { "sh", "-c", (char *)run, self };
    ssize_t n = readlink("/proc/self/exe", self, sizeof self - 1);
    if (n <= 0) return 1;
    for (int i = 1; i < argc && i < 12; i++) args[3 + i] = argv[i];
    execv("/bin/sh", args);
    return 1;
}
