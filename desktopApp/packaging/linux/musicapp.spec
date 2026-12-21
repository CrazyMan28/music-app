# MusicApp - RPM built from the jpackage app image by build-rpm.sh.
#
# jpackage's own RPM cannot carry the dependencies this app needs: Compose does not expose
# --linux-package-deps and the generated spec turns automatic dependency generation off, so a
# Fedora install would declare no library requirements at all and no way to pull in VLC.
# Packaging the app image with this spec gives full control over Requires and Recommends.

# The payload is a jlink'd JRE plus jars: nothing to strip, no debuginfo, no bytecode compile.
%global debug_package %{nil}
%global __os_install_post %{nil}
%global _build_id_links none
# Never advertise or scan the bundled libraries; the Requires below are the real contract.
%global __requires_exclude_from ^/opt/musicapp/.*$
%global __provides_exclude_from ^/opt/musicapp/.*$

Name:           musicapp
Version:        %{app_version}
Release:        1%{?dist}
Summary:        Describe a song and MusicApp finds, downloads and plays it
License:        Proprietary
Vendor:         CrazyMan28
URL:            https://github.com/CrazyMan28/music-app
AutoReqProv:    no

# Soname-based, so they resolve on any Fedora release (and RHEL-likes). These are what the
# bundled JRE's AWT/Skiko natives link against.
Requires:       xdg-utils
Requires:       libX11.so.6()(64bit)
Requires:       libXext.so.6()(64bit)
Requires:       libXi.so.6()(64bit)
Requires:       libXrender.so.1()(64bit)
Requires:       libXtst.so.6()(64bit)
Requires:       libfreetype.so.6()(64bit)
Requires:       libfontconfig.so.1()(64bit)
Requires:       libasound.so.2()(64bit)
Requires:       libGL.so.1()(64bit)
# GCC's OpenMP runtime: the built-in on-device AI engine (llama.cpp) links against it.
Requires:       libgomp.so.1()(64bit)

# Playback uses the system VLC. On Fedora it is only in RPM Fusion, so this is a weak
# dependency: dnf pulls it in when RPM Fusion is enabled and installs the app regardless. The app
# tells the user how to enable RPM Fusion if VLC is missing.
Recommends:     vlc

%description
MusicApp turns a plain-text request into a downloaded song. Describe what you want, pick the
right match, and it lands in your library. Playlists, liked songs and labels sync between your
devices through a relay you host, or straight to your PC.

%install
rm -rf %{buildroot}
mkdir -p %{buildroot}/opt/musicapp %{buildroot}%{_bindir} %{buildroot}%{_datadir}/applications
cp -a %{app_image}/. %{buildroot}/opt/musicapp/
ln -s /opt/musicapp/bin/MusicApp %{buildroot}%{_bindir}/musicapp
install -m 0644 %{desktop_file} %{buildroot}%{_datadir}/applications/musicapp.desktop

%post
/usr/bin/update-desktop-database -q %{_datadir}/applications >/dev/null 2>&1 || :

%postun
/usr/bin/update-desktop-database -q %{_datadir}/applications >/dev/null 2>&1 || :

%files
%defattr(-,root,root,-)
/opt/musicapp
%{_bindir}/musicapp
%{_datadir}/applications/musicapp.desktop
