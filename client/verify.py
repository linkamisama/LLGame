#!/usr/bin/env python3
"""双客户端自动验证: 登录 / 玩家列表 / 聊天广播 / Ping-Pong。

用法:
    python tests/verify.py 127.0.0.1 9000
    python tests/verify.py 106.52.75.214 9000
"""
import socket
import struct
import sys
import threading
import time

HOST = sys.argv[1] if len(sys.argv) > 1 else "127.0.0.1"
PORT = int(sys.argv[2]) if len(sys.argv) > 2 else 9000

C2S_LOGIN, S2C_LOGIN_RESP = 101, 201
C2S_CHAT, S2C_CHAT = 102, 301
C2S_PING, S2C_PONG = 104, 202
S2C_PLAYER_LIST, S2C_NOTIFY = 303, 304
NAME = {
    101: "C2S_LOGIN", 201: "LOGIN_RESP", 102: "C2S_CHAT", 301: "CHAT",
    104: "C2S_PING", 202: "PONG", 303: "PLAYER_LIST", 304: "NOTIFY",
}


def enc(cmd: int, body: str = "") -> bytes:
    payload = body.encode("utf-8")
    return struct.pack("<IH", 6 + len(payload), cmd) + payload


def dec(buf: bytes):
    if len(buf) < 6:
        return None, buf
    length = struct.unpack("<I", buf[:4])[0]
    if length < 6 or length > 1024 * 1024:
        return ("BAD", ""), b""
    if len(buf) < length:
        return None, buf
    cmd = struct.unpack("<H", buf[4:6])[0]
    body = buf[6:length].decode("utf-8", "replace")
    return (cmd, body), buf[length:]


class Client:
    def __init__(self, name: str):
        self.name = name
        self.sock = socket.create_connection((HOST, PORT), timeout=5)
        self.sock.settimeout(0.4)
        self.buf, self.got, self.running = b"", [], True
        threading.Thread(target=self.loop, daemon=True).start()

    def loop(self):
        while self.running:
            try:
                data = self.sock.recv(8192)
                if not data:
                    break
                self.buf += data
                while True:
                    pkt, self.buf = dec(self.buf)
                    if pkt is None:
                        break
                    if pkt[0] == "BAD":
                        break
                    self.got.append(pkt)
            except socket.timeout:
                continue
            except OSError:
                break

    def send(self, cmd: int, body: str = ""):
        self.sock.sendall(enc(cmd, body))
        print(f"[{self.name}] -> {NAME.get(cmd, cmd)} | {body}")

    def close(self):
        self.running = False
        # 不主动 close: 后台线程可能在 recv 中, 关闭会抛 WinError 10038。
        # 进程退出时由系统回收 socket 即可。


def has(client: Client, cmd: int, needle: str = None) -> bool:
    return any(k == cmd and (needle is None or needle in b)
               for k, b in client.got)


def main():
    print(f"连接 {HOST}:{PORT} ...")
    try:
        alice = Client("Alice")
        alice.send(C2S_LOGIN, "Alice")
        time.sleep(0.4)
        alice2 = Client("Alice2")
        alice2.send(C2S_LOGIN, "Alice2")
        time.sleep(0.8)

        print("\n--- 登录检查 ---")
        checks = {
            "Alice 收到登录响应": has(alice, S2C_LOGIN_RESP),
            "Alice2 收到登录响应": has(alice2, S2C_LOGIN_RESP),
            "Alice 收到玩家列表": has(alice, S2C_PLAYER_LIST),
            "Alice 收到 Alice2 加入通知": has(alice, S2C_NOTIFY, "Alice2"),
        }

        msg = "你好, 这是自动验证消息"
        alice2.send(C2S_CHAT, msg)
        time.sleep(1.2)
        print("\n--- 聊天广播检查 ---")
        checks["Alice 收到 Alice2 的聊天"] = has(alice, S2C_CHAT, "Alice2")
        checks["Alice2 自己也收到"] = has(alice2, S2C_CHAT, "Alice2")

        alice.send(C2S_PING)
        time.sleep(0.6)
        print("\n--- PING/PONG 检查 ---")
        checks["Alice 收到 PONG"] = has(alice, S2C_PONG)

        print("\n--- Alice 收到的全部包 ---")
        for cmd, body in alice.got:
            print(" ", NAME.get(cmd, cmd), "|", body)

        print("\n--- 结果 ---")
        for label, ok in checks.items():
            print(("  OK   " if ok else "  FAIL ") + label)
        all_ok = all(checks.values())
        print("\n结论:", "全部通过" if all_ok else "存在失败项")
        alice.close()
        alice2.close()
        return 0 if all_ok else 1
    except Exception as e:
        print("验证失败:", type(e).__name__, e)
        print("可能原因: 服务未启动 / 防火墙未放行 9000 / 公网 IP 有误")
        return 1


if __name__ == "__main__":
    sys.exit(main())
