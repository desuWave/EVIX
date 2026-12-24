#include <stdio.h>
#include <stdlib.h>
#include <stdint.h>
#include <string.h>
#include <dirent.h>
#include <dlfcn.h>
#include <unistd.h>
#include <limits.h>
#include <sys/stat.h>
#include <strings.h>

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

#define EXTENSION_LIMIT 5

static const struct
{
    const char *name;
    off_t size;
}
extension_catalog[] = {
    {
        "System.Runtime.Numerics.dll",
        135168
    },
    {
        "System.Collections.Immutable.dll",
        241152
    },
    {
        "System.Reflection.Metadata.dll",
        493568
    },
    {
        "System.IO.MemoryMappedFiles.dll",
        39936
    }
    ,
    {
        "System.IO.Compression.Brotli.dll",
        30720
    }
};

static const char *filename_of(
    const char *path)
{
    const char *slash = strrchr(path, '/');

    return slash ? slash + 1 : path;
}

static void validate_extension(
    const char *path)
{
    if (!path ||
        path[0] != '/' ||
        strchr(path, ':') ||
        strchr(path, '\n') ||
        strchr(path, '\r'))
    {
        fail("Invalid extension path");
    }

    const char *name = filename_of(path);

    off_t expected_size = -1;

    for (size_t i = 0;
         i < sizeof(extension_catalog) /
             sizeof(extension_catalog[0]);
         i++)
    {
        if (strcmp(
                name,
                extension_catalog[i].name) == 0)
        {
            expected_size =
                extension_catalog[i].size;

            break;
        }
    }

    if (expected_size < 0)
        fail("Extension outside pilot catalog");

    struct stat status;

    if (lstat(path, &status) != 0 ||
        !S_ISREG(status.st_mode))
    {
        fail("Extension is not a regular file");
    }

    if (status.st_size != expected_size)
        fail("Extension size mismatch");

    char canonical[PATH_MAX];

    if (!realpath(path, canonical) ||
        strcmp(path, canonical) != 0)
    {
        fail("Noncanonical extension path");
    }

    if (access(path, R_OK) != 0)
        fail("Extension unavailable");
}

static char *create_tpa(
    const char *runtime,
    const char *const *extensions,
    unsigned int extension_count)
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
        for (unsigned int i = 0;
             i < extension_count;
             i++)
        {
            if (strcasecmp(
                    entry->d_name,
                    filename_of(extensions[i])) == 0)
            {
                fail("Extension TPA collision");
            }
        }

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

    printf(
        "EVIX_CLR_BASE_TPA_COUNT=%u\n",
        count);

    for (unsigned int i = 0;
         i < extension_count;
         i++)
    {
        const char *extension = extensions[i];

        validate_extension(extension);

        size_t length = strlen(extension);

        char *next = realloc(
            result, used + length + 2);

        if (!next)
            fail("Extension TPA allocation");

        result = next;

        memcpy(
            result + used,
            extension,
            length);

        used += length;

        result[used++] = ':';
        result[used] = '\0';

        count++;

        printf(
            "EVIX_CLR_EXTENSION_PATH=%s\n",
            extension);
    }

    printf(
        "EVIX_CLR_EXTENSION_TPA_COUNT=%u\n",
        extension_count);

    printf("EVIX_CLR_TPA_COUNT=%u\n", count);

    return result;
}

int main(int argc, char **argv)
{
    if (argc < 3)
    {
        fprintf(stderr,
            "Usage: evix-clr RUNTIME [--extension DLL]... ASSEMBLY [ARGS]\n");

        return 2;
    }

    const char *runtime = argv[1];

    const char *extensions[EXTENSION_LIMIT];

    unsigned int extension_count = 0;

    int assembly_index = 2;

    while (assembly_index < argc &&
           strcmp(argv[assembly_index],
                  "--extension") == 0)
    {
        if (assembly_index + 2 >= argc)
            fail("Incomplete extension arguments");

        if (extension_count >= EXTENSION_LIMIT)
            fail("Extension count limit exceeded");

        const char *extension =
            argv[assembly_index + 1];

        validate_extension(extension);

        for (unsigned int i = 0;
             i < extension_count;
             i++)
        {
            if (strcasecmp(
                    filename_of(extensions[i]),
                    filename_of(extension)) == 0)
            {
                fail("Duplicate runtime extension");
            }
        }

        extensions[extension_count++] =
            extension;

        assembly_index += 2;
    }

    if (assembly_index >= argc)
        fail("Managed assembly argument missing");

    const char *assembly =
        argv[assembly_index];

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

    char *tpa = create_tpa(
        runtime, extensions, extension_count);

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
        argc - assembly_index - 1,
        (const char **)(argv + assembly_index + 1),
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
