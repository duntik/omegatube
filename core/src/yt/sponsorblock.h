#pragma once

#include <string>
#include <vector>

namespace omega::yt {

struct SkipSegment {
    std::string category;  // sponsor, selfpromo, interaction, intro, outro, preview, music_offtopic, filler
    double start_s = 0, end_s = 0;
};

// SponsorBlock (sponsor.ajay.app). Privacy-preserving lookup: only the first 4 hex chars of the
// video id's SHA-256 are sent; matching videos are filtered locally.
bool sponsor_segments(const std::string& video_id, std::vector<SkipSegment>& out, std::string& error);

// DeArrow (dearrow.ajay.app, same server): the community's title and thumbnail for a video, empty when it kept
// YouTube's own or has none it trusts. thumbnail is the thumbnail server's URL (a WebP).
struct Branding {
    std::string video_id, title, thumbnail;
};

// Same privacy-preserving lookup as sponsor_segments, one request per video over one kept-alive connection.
// False (and nothing in out) when a request fails: the caller retries later rather than caching a gap.
bool dearrow_branding(const std::vector<std::string>& video_ids, std::vector<Branding>& out, std::string& error);

}  // namespace omega::yt
