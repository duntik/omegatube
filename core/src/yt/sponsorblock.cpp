#include "yt/sponsorblock.h"

#include <cctype>

#include <mbedtls/sha256.h>

#include <nlohmann/json.hpp>

#include "net/http.h"
#include "util/log.h"
#include "util/remote_config.h"

namespace omega::yt {
namespace {

constexpr const char* kCategories =
    "%5B%22sponsor%22,%22selfpromo%22,%22interaction%22,%22intro%22,%22outro%22,%22preview%22,"
    "%22music_offtopic%22,%22filler%22%5D";

std::string sha256_hex(const std::string& s) {
    unsigned char digest[32];
    mbedtls_sha256(reinterpret_cast<const unsigned char*>(s.data()), s.size(), digest, 0);
    static const char* hex = "0123456789abcdef";
    std::string out;
    for (unsigned char b : digest) {
        out += hex[b >> 4];
        out += hex[b & 15];
    }
    return out;
}

// DeArrow's rule: the first title / thumbnail is the best one, trusted when locked or not voted down. The original
// one in first place means the community kept YouTube's.
const nlohmann::json* trusted_first(const nlohmann::json& entry, const char* key) {
    auto list = entry.find(key);
    if (list == entry.end() || !list->is_array() || list->empty() || !(*list)[0].is_object()) return nullptr;
    const nlohmann::json& first = (*list)[0];
    if (first.value("original", false)) return nullptr;
    if (!first.value("locked", false) && first.value("votes", 0) < 0) return nullptr;
    return &first;
}

// A ">" before a word tells DeArrow's auto-formatter to leave that word alone: without a formatter it goes.
std::string clean_title(const std::string& title) {
    std::string out;
    for (size_t i = 0; i < title.size(); ++i) {
        bool word_start = i == 0 || std::isspace(static_cast<unsigned char>(title[i - 1]));
        bool word_next = i + 1 < title.size() && !std::isspace(static_cast<unsigned char>(title[i + 1]));
        if (title[i] == '>' && word_start && word_next) continue;
        out += title[i];
    }
    size_t begin = out.find_first_not_of(" \t\r\n"), end = out.find_last_not_of(" \t\r\n");
    return begin == std::string::npos ? "" : out.substr(begin, end - begin + 1);
}

void read_branding(const nlohmann::json& entry, Branding& b) {
    if (const nlohmann::json* t = trusted_first(entry, "titles")) {
        auto title = t->find("title");
        if (title != t->end() && title->is_string()) b.title = clean_title(title->get<std::string>());
    }
    if (const nlohmann::json* t = trusted_first(entry, "thumbnails")) {
        auto time = t->find("timestamp");
        // The thumbnail server keeps its renders by the exact time submitted: passed on as the API wrote it.
        if (time != t->end() && time->is_number() && time->get<double>() >= 0)
            b.thumbnail = cfg::str({"dearrow", "thumbnails"}) + "/api/v1/getThumbnail?videoID=" + b.video_id +
                          "&time=" + time->dump();
    }
}

}  // namespace

bool dearrow_branding(const std::vector<std::string>& video_ids, std::vector<Branding>& out, std::string& error) {
    out.clear();
    auto fail = [&](const std::string& why) {
        error = "dearrow: " + why;
        out.clear();
        return false;
    };
    net::Connection conn;
    for (const std::string& id : video_ids) {
        net::Request req;
        req.url = cfg::str({"dearrow", "api"}) + "/api/branding/" + sha256_hex(id).substr(0, 4);
        req.headers = {{"User-Agent", "OmegaTube"}};
        if (!conn.send(req) && !conn.send(req)) return fail(conn.error());  // one retry: TV Wi-Fi hiccups are common
        std::string body = conn.read_all(1024 * 1024);
        if (conn.status() == 404) {  // nothing submitted for any video of this prefix
            out.push_back({id, "", ""});
            continue;
        }
        if (conn.status() != 200) return fail("http " + std::to_string(conn.status()));
        nlohmann::json r = nlohmann::json::parse(body, nullptr, false);  // (a body cut at the limit fails here)
        if (!r.is_object()) return fail("invalid json");
        auto entry = r.find(id);
        Branding b{id, "", ""};
        try {
            if (entry != r.end()) read_branding(*entry, b);
        } catch (const nlohmann::json::exception& e) {  // a field of an unexpected type: YouTube's title and picture
            OLOG("dearrow %s: %s", id.c_str(), e.what());
            b = {id, "", ""};
        }
        out.push_back(b);
    }
    OLOG("dearrow: %zu videos", out.size());
    return true;
}

bool sponsor_segments(const std::string& video_id, std::vector<SkipSegment>& out, std::string& error) {
    out.clear();
    net::Request req;
    req.url = cfg::str({"sponsorblock", "api"}) + "/api/skipSegments/" + sha256_hex(video_id).substr(0, 4) +
              "?categories=" + kCategories + "&actionType=skip";
    req.headers = {{"User-Agent", "OmegaTube"}};
    net::Response res = net::fetch(req);
    if (res.status == 404) return true;  // no segments for any video of this prefix
    if (!res.ok()) {
        error = "sponsorblock: " + (res.error.empty() ? "http " + std::to_string(res.status) : res.error);
        return false;
    }
    nlohmann::json r = nlohmann::json::parse(res.body, nullptr, false);
    if (!r.is_array()) {
        error = "sponsorblock: invalid json";
        return false;
    }
    for (const auto& video : r) {
        if (video.value("videoID", "") != video_id) continue;
        for (const auto& seg : video.value("segments", nlohmann::json::array())) {
            const auto& range = seg.value("segment", nlohmann::json::array());
            if (range.size() != 2 || !range[0].is_number() || !range[1].is_number()) continue;
            out.push_back({seg.value("category", ""), range[0].get<double>(), range[1].get<double>()});
        }
    }
    OLOG("sponsorblock %s: %zu segments", video_id.c_str(), out.size());
    return true;
}

}  // namespace omega::yt
