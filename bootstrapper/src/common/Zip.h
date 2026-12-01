#pragma once
#include "Util.h"

namespace rbx::zip {

// extracts every entry under dest (entries can't climb out of it), progress(bytes written, total unpacked)
void Extract(const fs::path& zipFile, const fs::path& dest, const std::function<void(uint64_t, uint64_t)>& progress = {});

} // namespace rbx::zip
