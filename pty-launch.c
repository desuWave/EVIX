#include <unistd.h>
#include <fcntl.h>
#include <sys/ioctl.h>
#include <sys/file.h>
#include <sys/stat.h>
#include <sys/wait.h>
#include <sys/prctl.h>
#include <signal.h>
#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static void fail(const char *operation)
{
    perror(operation);
    _exit(126);
}

static int lease_run(int argc, char **argv)
{
    int terminal = strcmp(argv[1], "--lease-tty") == 0;

    if (argc < 6)
        return 2;

    char *end;
    long controller = strtol(argv[2], &end, 10);

    if (*end || controller <= 1)
        return 2;

    int separator = 3;

    while (separator < argc &&
           strcmp(argv[separator], "--") != 0)
        separator++;

    if (separator == 3 || separator + 1 >= argc ||
        separator - 3 > 1025)
        return 2;

    if ((long)getppid() != controller)
        return 126;

    for (int i = 3; i < separator; i++)
    {
        int fd = open(argv[i],
            O_RDONLY | O_CLOEXEC |
            O_NOFOLLOW | O_NONBLOCK);

        if (fd < 0)
            fail("open lease");

        struct stat st;

        if (fstat(fd, &st) < 0)
            fail("stat lease");

        if (!S_ISREG(st.st_mode))
        {
            errno = EINVAL;
            fail("invalid lease");
        }

        if (flock(fd, LOCK_SH | LOCK_NB) < 0)
            fail("acquire lease");
    }

    /*
     * Do not launch an orphaned request if its
     * controller died before lease acquisition.
     */
    if ((long)getppid() != controller)
        return 126;

    if (!terminal)
    {
        const char ready[] = "EVIX-LEASE-READY\n";

    if (write(STDOUT_FILENO,
              ready, sizeof(ready) - 1)
        != (ssize_t)(sizeof(ready) - 1))
        fail("lease readiness");

    }

    /*
     * In a terminal, interactive signals should
     * affect the component, not its lease owner.
     */
    if (terminal)
    {
        if (signal(SIGINT, SIG_IGN) == SIG_ERR ||
            signal(SIGQUIT, SIG_IGN) == SIG_ERR)
            fail("supervisor signals");
    }

    pid_t supervisor = getpid();

    pid_t child = fork();

    if (child < 0)
        fail("fork");

    if (child == 0)
    {
        /*
         * Direct child must not outlive a killed
         * supervisor. Check the fork/prctl race.
         */
        if (prctl(PR_SET_PDEATHSIG, SIGKILL,
                  0L, 0L, 0L) < 0)
            fail("parent death signal");

        if (getppid() != supervisor)
            _exit(126);

        if (terminal)
        {
            if (signal(SIGINT, SIG_DFL) == SIG_ERR ||
                signal(SIGQUIT, SIG_DFL) == SIG_ERR)
                fail("component signals");
        }

        execv(argv[separator + 1],
              argv + separator + 1);

        fail("component exec");
    }

    int status;
    pid_t result;

    do {
        result = waitpid(child, &status, 0);
    } while (result < 0 && errno == EINTR);

    if (result < 0)
        fail("waitpid");

    if (WIFEXITED(status))
        return WEXITSTATUS(status);

    if (WIFSIGNALED(status))
        return 128 + WTERMSIG(status);

    return 126;
}

int main(int argc, char **argv)
{
    if (argc >= 2 &&
        (strcmp(argv[1], "--lease-run") == 0 ||
         strcmp(argv[1], "--lease-tty") == 0))
        return lease_run(argc, argv);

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
