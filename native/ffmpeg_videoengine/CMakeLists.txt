cmake_minimum_required(VERSION 3.22)

project(ffmpeg_videoengine LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

set(FFMPEG_ROOT "" CACHE PATH "Root directory containing FFmpeg include and lib folders")

if(NOT FFMPEG_ROOT)
    message(FATAL_ERROR "Set FFMPEG_ROOT to a Mac Catalyst FFmpeg build root.")
endif()

find_path(FFMPEG_INCLUDE_DIR
    NAMES libavformat/avformat.h
    PATHS "${FFMPEG_ROOT}/include"
    NO_DEFAULT_PATH)

if(NOT FFMPEG_INCLUDE_DIR)
    message(FATAL_ERROR "Could not find FFmpeg headers under ${FFMPEG_ROOT}/include.")
endif()

function(find_ffmpeg_library out_var)
    find_library(${out_var}
        NAMES ${ARGN}
        PATHS "${FFMPEG_ROOT}/lib"
        NO_DEFAULT_PATH)

    if(NOT ${out_var})
        message(FATAL_ERROR "Could not find FFmpeg library for ${out_var} under ${FFMPEG_ROOT}/lib.")
    endif()
endfunction()

find_ffmpeg_library(AVFILTER_LIBRARY avfilter avfilter.11)
find_ffmpeg_library(AVFORMAT_LIBRARY avformat avformat.62)
find_ffmpeg_library(AVCODEC_LIBRARY avcodec avcodec.62)
find_ffmpeg_library(SWSCALE_LIBRARY swscale swscale.9)
find_ffmpeg_library(SWRESAMPLE_LIBRARY swresample swresample.6)
find_ffmpeg_library(AVUTIL_LIBRARY avutil avutil.60)

add_library(ffmpeg_videoengine SHARED
    audio_timing.cpp
    decodeplan.cpp
    engine.cpp
    filtergraph.cpp
    hwaccel.cpp
    interop.cpp
    keyframes.cpp
    metadata.cpp)

target_include_directories(ffmpeg_videoengine
    PRIVATE
        "${CMAKE_CURRENT_SOURCE_DIR}"
        "${FFMPEG_INCLUDE_DIR}")

target_link_libraries(ffmpeg_videoengine
    PRIVATE
        "${AVFILTER_LIBRARY}"
        "${AVFORMAT_LIBRARY}"
        "${AVCODEC_LIBRARY}"
        "${SWSCALE_LIBRARY}"
        "${SWRESAMPLE_LIBRARY}"
        "${AVUTIL_LIBRARY}")

if(APPLE)
    find_library(AUDIOTOOLBOX_FRAMEWORK AudioToolbox)
    find_library(COREFOUNDATION_FRAMEWORK CoreFoundation)
    find_library(COREMEDIA_FRAMEWORK CoreMedia)
    find_library(COREVIDEO_FRAMEWORK CoreVideo)
    find_library(SECURITY_FRAMEWORK Security)
    find_library(VIDEOTOOLBOX_FRAMEWORK VideoToolbox)

    target_link_libraries(ffmpeg_videoengine
        PRIVATE
            "${AUDIOTOOLBOX_FRAMEWORK}"
            "${COREFOUNDATION_FRAMEWORK}"
            "${COREMEDIA_FRAMEWORK}"
            "${COREVIDEO_FRAMEWORK}"
            "${SECURITY_FRAMEWORK}"
            "${VIDEOTOOLBOX_FRAMEWORK}")

    set_target_properties(ffmpeg_videoengine PROPERTIES
        INSTALL_RPATH "@loader_path"
        BUILD_WITH_INSTALL_RPATH ON)

    target_link_options(ffmpeg_videoengine PRIVATE "-Wl,-rpath,@loader_path")
endif()
