# x86-64 Debian build host for gamadril's hz-b500-linux (Tina SDK).
# Runs on Apple Silicon through Rosetta (OrbStack) or QEMU.
FROM --platform=linux/amd64 debian:12

ENV DEBIAN_FRONTEND=noninteractive
RUN apt-get update && apt-get install -y --no-install-recommends \
        build-essential binutils git gawk flex bison gettext patch diffutils perl file \
        wget curl rsync unzip zip bzip2 gzip xz-utils cpio tar pkg-config \
        libncurses-dev zlib1g-dev libssl-dev libelf-dev python3 python-is-python3 \
        device-tree-compiler util-linux e2fsprogs dosfstools gcc-riscv64-linux-gnu \
        cmake bc ca-certificates locales procps \
        libfreetype-dev \
    && rm -rf /var/lib/apt/lists/* \
    && useradd -m -s /bin/bash build

