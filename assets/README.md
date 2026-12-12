The CWAN logo (`cwan.svg`) and the play icon (`cwan-play.svg`) are original placeholder artwork for this fork.
They use no Wobbly Life, CKAN or Kerbal Space Program artwork or fonts.

`GUI/Resources/ksp.png` is the Play button and graph root icon, rendered from `cwan-play.svg`.
The file keeps its old name because the `EmbeddedImages.ksp` resource is referenced from many places.

To rebuild the images from the SVG masters (Inkscape and icotool):

    for s in 16 32 48 64 96 128 256; do inkscape cwan.svg -o cwan-$s.png -w $s -h $s; done
    inkscape cwan.svg -o /tmp/cwan-24.png -w 24 -h 24
    icotool -c -o cwan.ico cwan-16.png /tmp/cwan-24.png cwan-32.png cwan-48.png cwan-64.png cwan-128.png cwan-256.png

`cwan.icns` holds PNG chunks (icp4, icp5, icp6, ic07, ic08, ic09) of the same render.
