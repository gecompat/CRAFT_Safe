"""Verify the synthetic pilot archive without loading or running an image."""
import hashlib
import json
import sys
import tarfile
from pathlib import Path


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def read_json(archive, name):
    member = archive.getmember(name)
    require(member.isfile() and member.size < 1024 * 1024, "Invalid archive metadata file")
    with archive.extractfile(member) as stream:
        return json.load(stream)


def verify(directory):
    manifest = json.loads((directory / "manifest.json").read_text(encoding="utf-8-sig"))
    info = manifest["archive"]
    require(info["file"] == "safe-pilot-images.tar", "Unexpected archive name")
    path = directory / info["file"]
    require(path.stat().st_size == info["sizeBytes"], "Archive size mismatch")
    with path.open("rb") as stream:
        require(hashlib.file_digest(stream, "sha256").hexdigest() == info["sha256"],
                "Archive digest mismatch")
    images = manifest["images"]
    require(sorted(image["role"] for image in images) == ["probe", "service"], "Expected two roles")
    expected = {image["tag"]: image for image in images}
    with tarfile.open(path, "r:") as archive:
        entries = read_json(archive, "manifest.json")
        require(len(entries) == len(expected), "Unexpected archived image count")
        for entry in entries:
            tags = entry["RepoTags"]
            require(len(tags) == 1 and tags[0] in expected, "Unexpected archived tag")
            image = expected.pop(tags[0])
            member = archive.getmember(entry["Config"])
            require(member.isfile() and member.size < 1024 * 1024, "Invalid image configuration")
            with archive.extractfile(member) as stream:
                raw = stream.read()
            require("sha256:" + hashlib.sha256(raw).hexdigest() == image["configurationDigest"],
                    "Image configuration digest mismatch")
            if image["id"] != image["configurationDigest"]:
                descriptor = image["id"]
                require(descriptor.startswith("sha256:") and len(descriptor) == 71,
                        "Invalid image manifest digest")
                index = read_json(archive, "index.json")
                matches = [item for item in index["manifests"] if item["digest"] == descriptor]
                require(len(matches) == 1, "Image missing from OCI index")
                member = archive.getmember("blobs/sha256/" + descriptor.split(":")[1])
                require(member.isfile() and member.size < 1024 * 1024, "Invalid image manifest")
                with archive.extractfile(member) as stream:
                    image_manifest = stream.read()
                require("sha256:" + hashlib.sha256(image_manifest).hexdigest() == descriptor,
                        "Image manifest digest mismatch")
                require(json.loads(image_manifest)["config"]["digest"] == image["configurationDigest"],
                        "Image manifest references a different configuration")
            configuration = json.loads(raw)
            require(configuration["os"] == "linux" and configuration["architecture"] == "amd64",
                    "Unexpected platform")
            settings = configuration["config"]
            require(settings["User"] == image["user"] == "1654:1654", "Unexpected user")
            require(settings["Entrypoint"] == image["entrypoint"], "Unexpected entrypoint")
            require(settings["Labels"]["org.opencontainers.image.revision"] == manifest["sourceRevision"],
                    "Unexpected source revision")
    require(not expected, "Missing archived image")
    print("Archive digest and both linux/amd64 image configurations verified.")


if __name__ == "__main__":
    verify(Path(sys.argv[1]))
