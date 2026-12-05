#include <unistd.h>
#include <fcntl.h>
#include <sys/ioctl.h>
#include <stdio.h>
#include <stdlib.h>

static void fail(const char *operation)
{
    perror(operation);
    _exit(126);
}

int main(int argc, char **argv)
{
    if (argc < 3)
        return 2;

    if (setsid() < 0)
        fail("setsid");

    int fd = open(argv[1], O_RDWR | O_NOCTTY);

    if (fd < 0)
        fail("open slave");

    if (ioctl(fd, TIOCSCTTY, 0) < 0)
        fail("TIOCSCTTY");

    for (int i = 0; i < 3; i++)
    {
        if (dup2(fd, i) < 0)
            fail("dup2");
    }

    if (fd > 2)
        close(fd);

    execvp(argv[2], argv + 2);

    fail("execvp");
}
