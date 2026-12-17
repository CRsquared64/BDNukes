#!/bin/bash
# Encodes a folder of fNNNN.jpg frames (30 fps) into three copies: full 1080p, phone landscape 720p, phone portrait 9:16
# (the 16:9 picture over a blurred copy of itself). Uses OpenH264 (no libx264 here).
#   tools/dev/encode-trailer.sh <frames dir> <frame count> <out prefix> [audio.wav]
# Relative audio paths start in the caller's directory. Relative output prefixes start in the frames directory.
set -e
D="$1"; N="$2"; P="$3"; FADE=$(python3 -c "print(max(0,$N/30-0.8))")
audio=()
if [[ -n ${4:-} ]]; then
    wav=$(realpath -e -- "$4")
    duration=$(python3 -c "print($N/30)")
    audio=(-i "$wav" -af "apad,atrim=duration=$duration,afade=t=in:st=0:d=0.7,afade=t=out:st=$FADE:d=0.8"
           -c:a aac -b:a 192k)
fi
cd "$D"
encode() {
    ffmpeg -y -loglevel error -framerate 30 -i f%04d.jpg "${audio[@]}" -frames:v "$N" "$@"
}
encode -vf "scale=1920:1080:flags=lanczos,fade=t=in:st=0:d=0.7,fade=t=out:st=$FADE:d=0.8,format=yuv420p" -c:v libopenh264 -b:v 14M -movflags +faststart "$P-1080p.mp4"
encode -vf "scale=1280:720:flags=lanczos,fade=t=in:st=0:d=0.7,fade=t=out:st=$FADE:d=0.8,format=yuv420p" -c:v libopenh264 -b:v 5M -movflags +faststart "$P-phone.mp4"
encode -filter_complex "[0:v]split[a][b];[a]scale=720:1280:force_original_aspect_ratio=increase,crop=720:1280,boxblur=24:4,eq=brightness=-0.12[bg];[b]scale=720:-2[fg];[bg][fg]overlay=(W-w)/2:(H-h)/2,fade=t=in:st=0:d=0.7,fade=t=out:st=$FADE:d=0.8,format=yuv420p" -c:v libopenh264 -b:v 4M -movflags +faststart "$P-portrait.mp4"
ls -la "$P"-*.mp4
