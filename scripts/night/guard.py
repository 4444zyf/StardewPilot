"""Start a journaled child, restrict writes on Linux, and reap detached descendants."""
import ctypes as C
import errno
import os
import platform
import select
import signal
import sys
import time

LIBC = C.CDLL(None, use_errno=True)
PR_SET_CHILD_SUBREAPER = 36
PR_SET_NO_NEW_PRIVS = 38


def check(result):
    if result < 0:
        error = C.get_errno()
        raise OSError(error, os.strerror(error))
    return result


def restrict_writes(roots):
    # These architectures use the same syscall numbering. Fail closed on others.
    if platform.machine() not in ("x86_64", "aarch64"):
        raise RuntimeError("unsupported Landlock architecture")
    abi = check(LIBC.syscall(444, 0, 0, 1))
    if abi < 3:
        raise RuntimeError("Landlock ABI 3 or later is required")
    writes = sum(1 << bit for bit in (1, *range(4, 15)))
    if abi >= 5:
        writes |= 1 << 15  # Device ioctl.
    mask = C.c_uint64(writes)
    rules = check(LIBC.syscall(444, C.byref(mask), C.sizeof(mask), 0))
    for root in roots:
        fd = os.open(root, os.O_PATH | os.O_DIRECTORY)
        try:
            rule = C.create_string_buffer(12)
            C.c_uint64.from_buffer(rule).value = writes
            C.c_int.from_buffer(rule, 8).value = fd
            check(LIBC.syscall(445, rules, 1, C.byref(rule), 0))
        finally:
            os.close(fd)
    check(LIBC.prctl(PR_SET_NO_NEW_PRIVS, 1, 0, 0, 0))
    check(LIBC.syscall(446, rules, 0))
    os.close(rules)


def restrict_syscalls(mode):
    seccomp = C.CDLL("libseccomp.so.2", use_errno=True)
    seccomp.seccomp_init.restype = C.c_void_p
    seccomp.seccomp_rule_add.argtypes = [C.c_void_p, C.c_uint32, C.c_int, C.c_uint]
    seccomp.seccomp_load.argtypes = [C.c_void_p]
    ctx = seccomp.seccomp_init(0x7FFF0000)  # Allow by default.
    if not ctx:
        raise RuntimeError("seccomp_init failed")
    blocked = [b"io_uring_setup", b"ptrace", b"process_vm_writev", b"pidfd_getfd"]
    if mode in ("offline", "agent-offline"):
        blocked += [b"socket", b"socketpair"]
    if mode in ("agent", "agent-offline"):
        blocked += [
            b"chmod", b"fchmod", b"fchmodat", b"fchmodat2", b"chown", b"fchown", b"fchownat",
            b"lchown", b"utime", b"utimes", b"futimesat", b"utimensat", b"setxattr", b"lsetxattr",
            b"fsetxattr", b"removexattr", b"lremovexattr", b"fremovexattr",
        ]
    for name in blocked:
        syscall = seccomp.seccomp_syscall_resolve_name(name)
        if syscall != -1 and seccomp.seccomp_rule_add(ctx, 0x00050000 | errno.EPERM, syscall, 0):
            raise RuntimeError("could not block socket creation")
    if seccomp.seccomp_load(ctx):
        raise RuntimeError("seccomp_load failed")


def children():
    with open(f"/proc/self/task/{os.getpid()}/children", encoding="ascii") as stream:
        return [int(pid) for pid in stream.read().split()]


def send(pid, sig):
    try:
        os.kill(pid, sig)
    except ProcessLookupError:
        pass


def cleanup(leader):
    # Signal the primary group, then reap children that created their own sessions.
    send(-leader, signal.SIGTERM)
    until = time.monotonic() + 3
    force_at = time.monotonic() + 1
    while time.monotonic() < until:
        sig = signal.SIGKILL if time.monotonic() >= force_at else signal.SIGTERM
        for pid in children():
            send(pid, sig)
        try:
            while os.waitpid(-1, os.WNOHANG)[0]:
                pass
        except ChildProcessError:
            return True
        time.sleep(0.05)
    return False


def run(mode, roots, argv):
    # The supervisor must publish our process identity before any command can run.
    gate = 3
    if os.read(gate, 1) != b"1":
        return 1
    check(LIBC.prctl(PR_SET_CHILD_SUBREAPER, 1, 0, 0, 0))
    stopped = False

    def stop(_signal, _frame):
        nonlocal stopped
        stopped = True

    for sig in (signal.SIGTERM, signal.SIGINT, signal.SIGHUP):
        signal.signal(sig, stop)
    leader = os.fork()
    if not leader:
        os.close(gate)
        os.setsid()
        for sig in (signal.SIGTERM, signal.SIGINT, signal.SIGHUP):
            signal.signal(sig, signal.SIG_DFL)
        try:
            if mode == "namespace":
                # The trusted launcher must be able to write kernel UID/GID maps
                # while it sets up the child's namespace and mount restrictions.
                check(LIBC.prctl(PR_SET_NO_NEW_PRIVS, 1, 0, 0, 0))
            else:
                restrict_writes(roots)
            restrict_syscalls(mode)
            os.execvp(argv[0], argv)
        except (OSError, RuntimeError) as error:
            print(f"night-shift process guard: {error}", file=sys.stderr)
            os._exit(125)

    status = 143
    while not stopped:
        pid, result = os.waitpid(leader, os.WNOHANG)
        if pid:
            code = os.waitstatus_to_exitcode(result)
            status = code if code >= 0 else 128 - code
            break
        if select.select([gate], [], [], 0.1)[0] and not os.read(gate, 1):
            break
    if not cleanup(leader):
        print("night-shift process guard: descendants did not exit", file=sys.stderr)
        return 126
    return status


if __name__ == "__main__":
    end = sys.argv.index("--")
    sys.exit(run(sys.argv[1], sys.argv[2:end], sys.argv[end + 1:]))
