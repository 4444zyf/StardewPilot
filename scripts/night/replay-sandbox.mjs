import { existsSync } from "node:fs";
import { dirname, join } from "node:path";

export const vncArgs = (display, geometry) =>
  [display, "-rfbport", "-1", "-nolisten", "tcp", "-geometry", geometry, "-depth", "24"];

export function replaySandbox({ runner, args, phase, output, game, snapshot, plan, kit }) {
  const scripts = dirname(dirname(runner));
  const agent = join(dirname(scripts), "agent", "src");
  const readable = [
    "/usr", "/etc/ld.so.cache", "/etc/localtime", "/etc/X11", "/etc/fonts",
    dirname(process.execPath), game, dirname(snapshot), plan, dirname(kit),
    join(scripts, "selfplay"), join(scripts, "night"), join(agent, "bridge-client.ts"), join(agent, "wrapper", "files.ts"),
  ].filter(existsSync);
  return ["bwrap", ["--unshare-all", "--unshare-user", "--disable-userns", "--die-with-parent", "--new-session",
    "--tmpfs", "/tmp", "--proc", "/proc", "--dev", "/dev", "--tmpfs", "/dev/shm",
    ...["bin", "sbin", "lib", "lib64"].flatMap(name => ["--symlink", `usr/${name}`, `/${name}`]),
    ...[...new Set(readable)].flatMap(path => ["--ro-bind", path, path]),
    "--bind", phase, phase, "--bind", output, output,
    "--chdir", phase, "--setenv", "HOME", phase, "--setenv", "DISPLAY", ":88", "--unsetenv", "XAUTHORITY",
    "/bin/bash", "-c", `
      set -e
      mkdir -p /tmp/.X11-unix
      Xtigervnc ${vncArgs(":88", "1280x720").join(" ")} -ac > "$1" 2>&1 &
      display_pid=$!
      trap 'kill "$display_pid" 2>/dev/null || :' EXIT
      shift
      for i in {1..50}; do
        [ ! -S /tmp/.X11-unix/X88 ] || break
        kill -0 "$display_pid"
        sleep .1
      done
      [ -S /tmp/.X11-unix/X88 ]
      "$@"
    `, "night-replay", join(output, "display.log"), process.execPath, runner, ...args]];
}
