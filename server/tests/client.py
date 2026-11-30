#!/usr/bin/env python3
"""最小 TCP 测试客户端: 验证登录/聊天/移动/PING 与粘包拆包。

用法:
    python tests/client.py            # 连接 127.0.0.1:9000
    python tests/client.py 1.2.3.4 9000 Alice
"""
import socket
import struct
import sys
import threading
import time

CMD = {
    "C2S_LOGIN": 101, "S2C_LOGIN_RESP": 201,
    "C2S_CHAT": 102, "S2C_CHAT": 301,
    "C2S_MOVE": 103, "S2C_MOVE": 302,
    "S2C_PLAYER_LIST": 303, "S2C_NOTIFY": 304,
    "C2S_PING": 104, "S2C_PONG": 202,
}
CMD_NAME = {v: k for k, v in CMD.items()}


def encode(cmd: int, body: str) -> bytes:
    payload = body.encode("utf-8")
    return struct.pack("<IH", 6 + len(payload), cmd) + payload


class Client:
    def __init__(self, host: str, port: int, name: str):
        self.sock = socket.create_connection((host, port), timeout=5)
        # 连接阶段用超时防止卡住; 连接成功后必须恢复阻塞模式,
        # 否则 recv 空闲 5 秒就抛 timeout, 接收线程会静默退出, 再也收不到广播。
        self.sock.settimeout(None)
        self.name = name
        self.buf = b""
        self.running = True

    def send(self, cmd: int, body: str = ""):
        self.sock.sendall(encode(cmd, body))
        print(f"[send] {CMD_NAME.get(cmd, cmd)} | {body}")

    def recv_loop(self):
        try:
            while self.running:
                data = self.sock.recv(8192)
                if not data:
                    print("[info] 服务器断开连接")
                    break
                self.buf += data
                while True:
                    if len(self.buf) < 6:
                        break
                    (length,) = struct.unpack("<I", self.buf[:4])
                    if length < 6 or length > 1024 * 1024:
                        print("invalid packet length:", length)
                        return
                    if len(self.buf) < length:
                        break
                    cmd = struct.unpack("<H", self.buf[4:6])[0]
                    body = self.buf[6:length].decode("utf-8", "replace")
                    self.buf = self.buf[length:]
                    print(f"[recv] {CMD_NAME.get(cmd, cmd)} | {body}")
        except socket.timeout:
            # 万一仍带超时(旧代码), 继续等而不是退出
            if self.running:
                self.recv_loop()
        except OSError as e:
            if self.running:
                print(f"[info] 接收结束: {e}")

    def run(self):
        threading.Thread(target=self.recv_loop, daemon=True).start()
        self.send(CMD["C2S_LOGIN"], self.name)
        time.sleep(0.3)
        self.send(CMD["C2S_CHAT"], "hello from " + self.name)
        self.send(CMD["C2S_MOVE"], "12.5,8.0")
        self.send(CMD["C2S_PING"])

        while True:
            line = input("输入聊天内容(输入 quit 退出): ").strip()
            if line.lower() == "quit":
                break
            if line:
                self.send(CMD["C2S_CHAT"], line)
        self.running = False
        self.sock.close()


if __name__ == "__main__":
    host = sys.argv[1] if len(sys.argv) > 1 else "127.0.0.1"
    port = int(sys.argv[2]) if len(sys.argv) > 2 else 9000
    name = sys.argv[3] if len(sys.argv) > 3 else "Player"
    Client(host, port, name).run()
