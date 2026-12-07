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

    private RuntimeProcess() {}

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

        File app = new File(
            context.getFilesDir(), "evapt");

        directory(runtime);
        directory(app);

        AssetManager assets = context.getAssets();

        String[] files = assets.list("evruntime");

        if (files == null || files.length != 22)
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
            new File(app, "EV.Axml.dll"));

        return runtime;
    }

    private static String readOutput(File file)
        throws Exception {

        ByteArrayOutputStream output =
            new ByteArrayOutputStream();

        try (FileInputStream in =
                new FileInputStream(file)) {

            byte[] buffer = new byte[4096];

            int remaining = 65536;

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

        if (file.length() > 65536)
            result += "\nOUTPUT_TRUNCATED=YES\n";

        return result;
    }

    static String execute(
        Context context,
        String operation
    ) throws Exception {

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
            "evapt/EV.Axml.dll");

        File temporary = new File(
            context.getCacheDir(), "evruntime");

        directory(temporary);

        File report = new File(
            temporary, "execution.log");

        String apk =
            context.getApplicationInfo().sourceDir;

        ArrayList<String> command =
            new ArrayList<String>();

        command.add(executable.getAbsolutePath());
        command.add(runtime.getAbsolutePath());
        command.add(assembly.getAbsolutePath());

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

        ProcessBuilder builder =
            new ProcessBuilder(command);

        builder.directory(runtime);
        builder.redirectErrorStream(true);
        builder.redirectOutput(report);

        Map<String,String> environment =
            builder.environment();

        environment.clear();

        environment.put("PATH", "/system/bin");

        environment.put("HOME",
            context.getFilesDir().getAbsolutePath());

        environment.put("TMPDIR",
            temporary.getAbsolutePath());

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
                    readOutput(report) +
                    "\nEV_APT_MANAGED_EXECUTION=FAIL";
            }

            String result = readOutput(report);

            int code = process.exitValue();

            boolean success =
                code == 0 &&
                result.contains(
                    "EVIX_CLR_HOSTING=PASS") &&
                result.contains(
                    "EVIX_CLR_MANAGED_EXIT=0");

            return
                "ANDROID_UID=" +
                android.os.Process.myUid() + "\n" +
                "NATIVE_HOST=" + executable + "\n" +
                "MANAGED_RUNTIME_DIR=" + runtime + "\n" +
                result +
                "\nRUNTIME_PROCESS_EXIT=" + code +
                "\nEV_APT_MANAGED_EXECUTION=" +
                (success ? "PASS" : "FAIL");

        } finally {

            if (process.isAlive())
                process.destroyForcibly();
        }
    }
}
