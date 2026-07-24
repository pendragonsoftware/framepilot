#pragma once
#include <string>
#include <functional>
#include <iostream>

// Declare a C++ callback signature for log events.
typedef void (*LogCallback)(const char* message);

// Singleton Logger Class
class Logger {
public:
    static Logger& Instance() {
        static Logger instance;
        return instance;
    }

    // Method to set the log event handler from C#
    void SetLogCallback(LogCallback callback) {
        logCallback = callback;
    }

    // Method to raise the log event
    void LogMessage(const std::string& message) {
        if (logCallback) {
            logCallback(message.c_str());
        }
    }

private:
    Logger() : logCallback(nullptr) {}  // Private constructor for Singleton

    LogCallback logCallback; // Stores the callback function pointer
};

// Macro for easy log access in C++
#define LOG(message) Logger::Instance().LogMessage(message)