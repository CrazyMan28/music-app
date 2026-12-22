# MusicApp - RPM of the native GTK 4 app, built from a staged root by build-packages.sh
# (works on any host with rpmbuild; CI builds it on Ubuntu). Same package name as the old app, so
# `dnf install`/`dnf upgrade` replaces it in place; the library in ~/.local/share/musicapp is untouched.

# The payload is a self-contained .NET app: nothing to strip, no debuginfo, no bytecode compile.
%global debug_package %{nil}
%global __os_install_post %{nil}
%global _build_id_links none
# The bundled .NET runtime's libraries are private to /opt/musicapp: never advertise or scan them.
%global __requires_exclude_from ^/opt/musicapp/.*$
%global __provides_exclude_from ^/opt/musicapp/.*$

Name:           musicapp
Version:        %{app_version}
Release:        1%{?dist}
Summary:        Find, download and play songs
License:        LicenseRef-proprietary
Vendor:         CrazyMan28
URL:            https://github.com/CrazyMan28/music-app
AutoReqProv:    no

Requires:       glibc
Requires:       libstdc++
Requires:       openssl-libs
Requires:       ca-certificates
Requires:       gtk4 >= 4.12
Requires:       libadwaita >= 1.5
Requires:       gstreamer1
Requires:       gstreamer1-plugins-base
Requires:       gstreamer1-plugins-good
Requires:       adwaita-icon-theme
# OpenMP runtime for llama.cpp (the on-device AI)
Requires:       libgomp
# M4A/AAC downloads need libav; it is in Fedora (ffmpeg-free) and RPM Fusion, so it is a weak
# dependency that dnf installs when it can. Opus/WebM plays with plugins-base alone.
Recommends:     gstreamer1-plugin-libav
Recommends:     xdg-utils
# pactl: pause when headphones are unplugged (PulseAudio or PipeWire)
Recommends:     pulseaudio-utils

%description
MusicApp turns a plain-text request into a song in your library: search, download the right match
and play it with playlists, liked songs, shuffle and repeat. Native GTK 4 / libadwaita app with
media keys (MPRIS) and optional Discord "Listening to".

%install
rm -rf %{buildroot}
mkdir -p %{buildroot}
cp -a %{staged_root}/. %{buildroot}/

%post
/usr/bin/update-desktop-database -q %{_datadir}/applications >/dev/null 2>&1 || :
/usr/bin/gtk-update-icon-cache -q %{_datadir}/icons/hicolor >/dev/null 2>&1 || :

%postun
/usr/bin/update-desktop-database -q %{_datadir}/applications >/dev/null 2>&1 || :
/usr/bin/gtk-update-icon-cache -q %{_datadir}/icons/hicolor >/dev/null 2>&1 || :

%files
%defattr(-,root,root,-)
/opt/musicapp
%{_bindir}/musicapp
%{_datadir}/applications/io.github.crazyman28.MusicApp.desktop
%{_datadir}/metainfo/io.github.crazyman28.MusicApp.metainfo.xml
%{_datadir}/icons/hicolor/*/apps/io.github.crazyman28.MusicApp.png
