#include <stdio.h>
#include <stdlib.h>
#include <stdint.h>
#include <string.h>
#include <dirent.h>
#include <dlfcn.h>
#include <unistd.h>
#include <limits.h>

typedef int (*clr_init_t)(
    const char *,
    const char *,
    int,
    const char **,
    const char **,
    void **,
    unsigned int *
);

typedef int (*clr_exec_t)(
    void *,
    unsigned int,
    int,
    const char **,
    const char *,
    unsigned int *
);

typedef int (*clr_shutdown_t)(
    void *,
    unsigned int
);

static void fail(const char *message)
{
    fprintf(stderr,
        "EVIX_CLR_ERROR=%s\n", message);

    exit(1);
}

static char *join(
    const char *directory,
    const char *name)
{
    size_t size =
        strlen(directory) +
        strlen(name) + 2;

    char *result = malloc(size);

    if (!result)
        fail("Allocation");

    snprintf(result, size,
        "%s/%s", directory, name);

    return result;
}

static int is_dll(const char *name)
{
    size_t length = strlen(name);

    return length > 4 &&
        strcmp(name + length - 4, ".dll") == 0;
}

static char *create_tpa(const char *runtime)
{
    DIR *directory = opendir(runtime);

    if (!directory)
        fail("Runtime directory unavailable");

    char *result = calloc(1, 1);

    if (!result)
        fail("TPA allocation");

    size_t used = 0;
    unsigned int count = 0;

    struct dirent *entry;

    while ((entry = readdir(directory)) != NULL)
    {
        if (!is_dll(entry->d_name))
            continue;

        char *path = join(
            runtime, entry->d_name);

        size_t length = strlen(path);

        char *next = realloc(
            result, used + length + 2);

        if (!next)
            fail("TPA allocation");

        result = next;

        memcpy(result + used, path, length);

        used += length;

        result[used++] = ':';
        result[used] = '\0';

        count++;

        free(path);
    }

    closedir(directory);

    if (count == 0)
        fail("No managed assemblies");

    printf("EVIX_CLR_TPA_COUNT=%u\n", count);

    return result;
}

int main(int argc, char **argv)
{
    if (argc < 3)
    {
        fprintf(stderr,
            "Usage: evix-clr RUNTIME ASSEMBLY [ARGS]\n");

        return 2;
    }

    const char *runtime = argv[1];
    const char *assembly = argv[2];

    if (access(assembly, R_OK) != 0)
        fail("Managed assembly unavailable");

    setenv(
        "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT",
        "1", 1);

    char *library = join(
        runtime, "libcoreclr.so");

    void *module = dlopen(
        library, RTLD_NOW | RTLD_LOCAL);

    if (!module)
        fail(dlerror());

    puts("EVIX_CLR_DLOPEN=PASS");

    clr_init_t initialize =
        (clr_init_t)dlsym(
            module, "coreclr_initialize");

    clr_exec_t execute =
        (clr_exec_t)dlsym(
            module, "coreclr_execute_assembly");

    clr_shutdown_t shutdown =
        (clr_shutdown_t)dlsym(
            module, "coreclr_shutdown");

    if (!initialize || !execute || !shutdown)
        fail("Hosting symbols unavailable");

    puts("EVIX_CLR_SYMBOLS=PASS");

    char *tpa = create_tpa(runtime);

    char *app = strdup(assembly);

    if (!app)
        fail("Application directory allocation");

    char *slash = strrchr(app, '/');

    if (slash)
        *slash = '\0';
    else
    {
        free(app);
        app = strdup(".");
    }

    size_t native_size =
        strlen(runtime) +
        strlen(app) + 3;

    char *native = malloc(native_size);

    if (!native)
        fail("Native path allocation");

    snprintf(native, native_size,
        "%s:%s:", runtime, app);

    const char *keys[] = {
        "TRUSTED_PLATFORM_ASSEMBLIES",
        "APP_PATHS",
        "APP_CONTEXT_BASE_DIRECTORY",
        "NATIVE_DLL_SEARCH_DIRECTORIES"
    };

    const char *values[] = {
        tpa,
        app,
        app,
        native
    };

    void *host = NULL;

    unsigned int domain = 0;

    char executable[PATH_MAX];

    if (!realpath(argv[0], executable))
        fail("Host path");

    int status = initialize(
        executable,
        "EVIX",
        4,
        keys,
        values,
        &host,
        &domain);

    printf(
        "EVIX_CLR_INITIALIZE=0x%08x\n",
        (unsigned int)status);

    fflush(stdout);

    if (status < 0)
        return 3;

    unsigned int managed_exit = 0;

    status = execute(
        host,
        domain,
        argc - 3,
        (const char **)(argv + 3),
        assembly,
        &managed_exit);

    printf(
        "EVIX_CLR_EXECUTE=0x%08x\n",
        (unsigned int)status);

    printf(
        "EVIX_CLR_MANAGED_EXIT=%u\n",
        managed_exit);

    fflush(stdout);

    int shutdown_status = shutdown(
        host, domain);

    printf(
        "EVIX_CLR_SHUTDOWN=0x%08x\n",
        (unsigned int)shutdown_status);

    fflush(stdout);

    if (status < 0)
        return 4;

    if (shutdown_status < 0)
        return 5;

    puts("EVIX_CLR_HOSTING=PASS");

    return (int)(managed_exit & 255);
}
