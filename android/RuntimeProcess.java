package org.evix.android;

import android.content.Context;
import android.content.res.AssetManager;
import android.system.Os;
import android.system.OsConstants;
import android.system.ErrnoException;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.FileInputStream;
import java.io.InputStream;

import java.nio.charset.StandardCharsets;

import java.util.ArrayList;
import java.util.Map;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;

final class RuntimeProcess {

    private static final AtomicBoolean busy =
        new AtomicBoolean(false);

    private static final int MANAGED_COUNT = 39;
    private static final int OUTPUT_LIMIT = 65536;

    private RuntimeProcess() {}

    private static volatile String clipboardEndpoint;

    static void setClipboardEndpoint(String endpoint) {
        clipboardEndpoint = endpoint;
    }

    private static void configureClipboard(
        Map<String,String> environment
    ) {
        String endpoint = clipboardEndpoint;

        if (endpoint != null)
            environment.put(
                "EVIX_CLIPBOARD_SOCKET", endpoint);
    }

    static boolean acquire() {
        return busy.compareAndSet(false, true);
    }

    static void release() {
        busy.set(false);
    }

    private static void directory(File file)
        throws Exception {

        if (!file.isDirectory() && !file.mkdirs())
            throw new Exception(
                "Cannot create " + file);
    }

    private static void copyAsset(
        AssetManager assets,
        String name,
        File output
    ) throws Exception {

        try (
            InputStream in = assets.open(name);
            FileOutputStream out =
                new FileOutputStream(output)
        ) {
            byte[] buffer = new byte[32768];
            int n;

            while ((n = in.read(buffer)) != -1)
                out.write(buffer, 0, n);
        }
    }

    private static void link(
        File nativeDir,
        String nativeName,
        File runtimeDir,
        String runtimeName
    ) throws Exception {

        File source =
            new File(nativeDir, nativeName);

        if (!source.isFile())
            throw new Exception(
                "Missing native file: " + source);

        File destination =
            new File(runtimeDir, runtimeName);

        try {
            Os.remove(destination.getAbsolutePath());
        }
        catch (ErrnoException ex) {
            if (ex.errno != OsConstants.ENOENT)
                throw ex;
        }

        Os.symlink(
            source.getAbsolutePath(),
            destination.getAbsolutePath());
    }

    private static File prepare(
        Context context,
        File nativeDir
    ) throws Exception {

        File runtime = new File(
            context.getFilesDir(), "evruntime");

        File apt = new File(
            context.getFilesDir(), "evapt");

        File core = new File(
            context.getFilesDir(), "evcore");

        directory(runtime);
        directory(apt);
        directory(core);

        AssetManager assets = context.getAssets();

        String[] files = assets.list("evruntime");

        if (files == null ||
            files.length != MANAGED_COUNT)
            throw new Exception(
                "Invalid managed runtime inventory");

        for (String name : files) {

            if (!name.endsWith(".dll") ||
                name.indexOf('/') >= 0)
                throw new Exception(
                    "Invalid runtime asset");

            copyAsset(
                assets,
                "evruntime/" + name,
                new File(runtime, name));
        }

        String[] names = {
            "libcoreclr.so",
            "libSystem.Native.so",
            "libSystem.IO.Compression.Native.so",
            "libSystem.Security.Cryptography.Native.OpenSsl.so"
        };

        for (String name : names)
            link(nativeDir, name, runtime, name);

        link(nativeDir, "libevix_crypto.so",
            runtime, "libcrypto.so.3");

        link(nativeDir, "libevix_ssl.so",
            runtime, "libssl.so.3");

        link(nativeDir, "libevix_z.so",
            runtime, "libz.so.1");

        copyAsset(
            assets,
            "evapt/EV.Axml.dll",
            new File(apt, "EV.Axml.dll"));

        copyAsset(
            assets,
            "EVIX.dll",
            new File(core, "EVIX.dll"));

        File pty = new File(
            nativeDir, "libevix_pty.so");

        if (!pty.canExecute())
            throw new Exception(
                "GNU PTY is not executable: " + pty);

        link(nativeDir,
            "libevix_pty.so",
            core,
            "evix-pty");

        if (!new File(core, "evix-pty").canExecute())
            throw new Exception(
                "GNU PTY link is not executable");

        return runtime;
    }

    private static String readOutput(File file, int limit)
        throws Exception {

        ByteArrayOutputStream output =
            new ByteArrayOutputStream();

        try (FileInputStream in =
                new FileInputStream(file)) {

            byte[] buffer = new byte[4096];

            int remaining = limit;

            while (remaining > 0) {

                int n = in.read(
                    buffer, 0,
                    Math.min(buffer.length, remaining));

                if (n == -1)
                    break;

                output.write(buffer, 0, n);
                remaining -= n;
            }
        }

        String result = new String(
            output.toByteArray(),
            StandardCharsets.UTF_8);

        if (file.length() > limit)
            result += "\nOUTPUT_TRUNCATED=YES\n";

        return result;
    }

    private static boolean containsLine(
        String output,
        String marker
    ) {
        for (String line : output.split("\\r?\\n")) {
            if (line.equals(marker))
                return true;
        }

        return false;
    }


    static Process startPersistent(Context context)
        throws Exception {

        File nativeDir = new File(
            context.getApplicationInfo()
                .nativeLibraryDir);

        File executable = new File(
            nativeDir, "libevix_clr.so");

        if (!executable.canExecute())
            throw new Exception(
                "Native host is not executable");

        File runtime = prepare(context, nativeDir);

        File assembly = new File(
            context.getFilesDir(),
            "evcore/EVIX.dll");

        File home = new File(
            context.getFilesDir(), "home");

        File temporary = new File(
            context.getCacheDir(), "evruntime");

        File packages = new File(
            home, ".evix/packages");

        directory(home);
        directory(temporary);
        directory(packages);

        ProcessBuilder builder =
            new ProcessBuilder(
                executable.getAbsolutePath(),
                runtime.getAbsolutePath(),
                assembly.getAbsolutePath());

        builder.directory(home);
        builder.redirectErrorStream(true);

        Map<String,String> environment =
            builder.environment();

        environment.clear();

        environment.put("PATH", "/system/bin");

        configureClipboard(environment);

        environment.put("EVIX_DIRECT_HOST",
            executable.getAbsolutePath());

        environment.put("EVIX_DIRECT_RUNTIME",
            runtime.getAbsolutePath());

        environment.put("HOME",
            home.getAbsolutePath());

        environment.put("TMPDIR",
            temporary.getAbsolutePath());

        environment.put("EVIX_PACKAGE_ROOT",
            packages.getCanonicalPath());

        environment.put("LD_LIBRARY_PATH",
            runtime.getAbsolutePath() + ":" +
            nativeDir.getAbsolutePath());

        environment.put(
            "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT",
            "1");

        return builder.start();
    }

    static String execute(
        Context context,
        String operation
    ) throws Exception {

        boolean presentation =
            operation.startsWith("present:");

        if (presentation)
            operation = "core:space stream " +
                operation.substring(8);

        final int outputLimit =
            presentation ? 6291456 : OUTPUT_LIMIT;

        boolean coreMode =
            operation.startsWith("core:");

        File nativeDir = new File(
            context.getApplicationInfo()
                .nativeLibraryDir);

        File executable = new File(
            nativeDir, "libevix_clr.so");

        if (!executable.canExecute())
            throw new Exception(
                "Native host is not executable: " +
                executable);

        File runtime = prepare(context, nativeDir);

        File assembly = new File(
            context.getFilesDir(),
            coreMode ?
                "evcore/EVIX.dll" :
                "evapt/EV.Axml.dll");

        File temporary = new File(
            context.getCacheDir(), "evruntime");

        File home = new File(
            context.getFilesDir(), "home");

        directory(temporary);
        directory(home);

        File packages = new File(
            home, ".evix/packages");

        directory(packages);

        File report = new File(
            temporary, "execution.log");

        String apk =
            context.getApplicationInfo().sourceDir;

        ArrayList<String> command =
            new ArrayList<String>();

        command.add(executable.getAbsolutePath());
        command.add(runtime.getAbsolutePath());
        command.add(assembly.getAbsolutePath());

        if (coreMode) {

            command.add("-c");
            command.add(operation.substring(5));

        } else {

            switch (operation) {

                case "info":
                case "list":
                case "hash":
                case "manifest":

                    command.add("--apk-" + operation);
                    command.add(apk);
                    break;

                case "resources":

                    command.add("--apk-resources");
                    command.add(apk);
                    command.add(context.getPackageName());
                    break;

                default:

                    throw new Exception(
                        "Unsupported operation");
            }
        }

        ProcessBuilder builder =
            new ProcessBuilder(command);

        builder.directory(
            coreMode ? home : runtime);

        builder.redirectErrorStream(true);
        builder.redirectOutput(report);

        Map<String,String> environment =
            builder.environment();

        environment.clear();

        environment.put("PATH", "/system/bin");

        configureClipboard(environment);

        environment.put("EVIX_DIRECT_HOST",
            executable.getAbsolutePath());

        environment.put("EVIX_DIRECT_RUNTIME",
            runtime.getAbsolutePath());

        environment.put("HOME",
            home.getAbsolutePath());

        environment.put("TMPDIR",
            temporary.getAbsolutePath());

        environment.put("EVIX_PACKAGE_ROOT",
            packages.getCanonicalPath());

        environment.put("LD_LIBRARY_PATH",
            runtime.getAbsolutePath() + ":" +
            nativeDir.getAbsolutePath());

        environment.put(
            "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT",
            "1");

        Process process = builder.start();

        try {

            process.getOutputStream().close();

            if (!process.waitFor(
                60, TimeUnit.SECONDS)) {

                process.destroyForcibly();

                process.waitFor(
                    3, TimeUnit.SECONDS);

                return "RUNTIME_TIMEOUT=YES\n" +
                    readOutput(report, outputLimit) +
                    (coreMode ?
                        "\nCORE_HOST_EXECUTION=FAIL" :
                        "\nEV_APT_MANAGED_EXECUTION=FAIL");
            }

            String result = readOutput(report, outputLimit);

            int code = process.exitValue();

            boolean hostSuccess =
                containsLine(result,
                    "EVIX_CLR_HOSTING=PASS") &&
                containsLine(result,
                    "EVIX_CLR_EXECUTE=0x00000000") &&
                containsLine(result,
                    "EVIX_CLR_SHUTDOWN=0x00000000");

            String header =
                "ANDROID_UID=" +
                android.os.Process.myUid() + "\n" +
                "NATIVE_HOST=" + executable + "\n" +
                "MANAGED_RUNTIME_DIR=" + runtime + "\n" +
                "MANAGED_ASSEMBLY=" + assembly + "\n";

            if (coreMode) {

                return header +
                    "CORE_SESSION_MODE=ONE_SHOT\n" +
                    result +
                    "\nCORE_PROCESS_EXIT=" + code +
                    "\nCORE_HOST_EXECUTION=" +
                    (hostSuccess ? "PASS" : "FAIL") +
                    "\nCORE_COMMAND_STATUS=" +
                    (hostSuccess ?
                        (code == 0 ? "SUCCESS" : "NONZERO") :
                        "UNKNOWN");

            }

            boolean aptSuccess =
                hostSuccess &&
                code == 0 &&
                containsLine(result,
                    "EVIX_CLR_MANAGED_EXIT=0");

            return header +
                result +
                "\nRUNTIME_PROCESS_EXIT=" + code +
                "\nEV_APT_MANAGED_EXECUTION=" +
                (aptSuccess ? "PASS" : "FAIL");

        } finally {

            if (process.isAlive())
                process.destroyForcibly();
        }
    }
}
