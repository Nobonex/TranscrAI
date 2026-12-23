cmake_minimum_required(VERSION 3.31)
project(TranscrAIVoxtral LANGUAGES C CXX)

# Keep ggml private to this library. Whisper.net ships its own incompatible build.
set(TRANSCRIBE_BUILD_TESTS OFF)
set(TRANSCRIBE_BUILD_EXAMPLES OFF)
set(TRANSCRIBE_X86_CONSERVATIVE ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
add_subdirectory("${TRANSCRIBE_SOURCE}" native EXCLUDE_FROM_ALL)
target_include_directories(transcribe PRIVATE "${TRANSCRIBE_SOURCE}/include")

add_library(voxtral SHARED $<TARGET_OBJECTS:transcribe>)
target_link_libraries(voxtral PRIVATE ggml)
target_link_options(voxtral PRIVATE "LINKER:--exclude-libs,ALL" "LINKER:--strip-debug")
set_target_properties(voxtral PROPERTIES OUTPUT_NAME transcribe)
