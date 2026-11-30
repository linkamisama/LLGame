#pragma once

#include <cstdint>
#include <functional>
#include <string>
#include <unordered_map>

#include "session.h"

namespace net {

// 消息分发器: cmd -> 处理函数。逻辑层通过 on() 注册, 网络层只管 dispatch。
class Dispatcher {
public:
    using Handler = std::function<void(Session&, const std::string&)>;

    void on(std::uint16_t cmd, Handler handler) {
        handlers_[cmd] = std::move(handler);
    }

    void dispatch(Session& session, std::uint16_t cmd,
                  const std::string& body) const {
        auto it = handlers_.find(cmd);
        if (it == handlers_.end()) {
            return;  // 未知消息号, 生产环境可记录并计数
        }
        it->second(session, body);
    }

private:
    std::unordered_map<std::uint16_t, Handler> handlers_;
};

}  // namespace net
