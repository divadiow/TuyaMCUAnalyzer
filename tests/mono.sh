#!/bin/sh
set -eu
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mcs -sdk:2 -out:"$work/ProtocolTests.exe" project/Protocol.cs project/Profile.cs tests/ProtocolTests.cs
mono "$work/ProtocolTests.exe"
mcs -sdk:2 -out:"$work/ProfileTests.exe" project/Protocol.cs project/Profile.cs tests/ProfileTests.cs
mono "$work/ProfileTests.exe"
resgen project/FormTuyaMCUAnalyzer.resx "$work/form.resources"
resgen project/Properties/Resources.resx "$work/properties.resources"
mcs -sdk:2 -r:System.Windows.Forms -r:System.Drawing -r:System.Data -r:System.Configuration \
  -resource:"$work/form.resources",TuyaMCUAnalyzer.FormTuyaMCUAnalyzer.resources \
  -resource:"$work/properties.resources",TuyaMCUAnalyzer.Properties.Resources.resources \
  -main:FormsTests -out:"$work/FormsTests.exe" project/*.cs project/Properties/*.cs tests/FormsTests.cs
cp -r project/profiles project/samples project/DP-Light.xml "$work/"
timeout 180 xvfb-run -a mono "$work/FormsTests.exe"
