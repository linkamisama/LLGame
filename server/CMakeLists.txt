cmake_minimum_required(VERSION 3.10)
project(game_server_demo CXX)

set(CMAKE_CXX_STANDARD 14)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_executable(game_server
    src/main.cpp
    src/database.cpp
    src/tcp_server.cpp
    src/game_logic.cpp
    src/map_network.cpp
)

find_package(PostgreSQL REQUIRED)
target_include_directories(game_server PRIVATE include ${PostgreSQL_INCLUDE_DIRS})
target_link_libraries(game_server ${PostgreSQL_LIBRARIES})

if(WIN32)
    target_link_libraries(game_server ws2_32)
endif()

if(UNIX)
    target_link_libraries(game_server pthread)
endif()
