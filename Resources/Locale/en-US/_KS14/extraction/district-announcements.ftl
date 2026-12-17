# Low-priority announcements: a belt or a sector's power lost or regained.
-ks-extraction-district-name = { $district ->
    [belt] belt
    [sector-0] north-east sector
    [sector-1] north-west sector
    [sector-2] south-west sector
    [sector-3] south-east sector
   *[other] district
}

ks-extraction-announce-district-power-lost = Power out: { -ks-extraction-district-name(district: $district) }.
ks-extraction-announce-district-power-restored = Power back: { -ks-extraction-district-name(district: $district) }.
