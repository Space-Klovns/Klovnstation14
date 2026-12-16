# Малозначимые объявления: потеря или возвращение питания пояса или сектора.
-ks-extraction-district-name = { $district ->
    [belt] пояс
    [sector-0] северо-восточный сектор
    [sector-1] северо-западный сектор
    [sector-2] юго-западный сектор
    [sector-3] юго-восточный сектор
   *[other] район
}

ks-extraction-announce-district-power-lost = Питание отключено: { -ks-extraction-district-name(district: $district) }.
ks-extraction-announce-district-power-restored = Питание восстановлено: { -ks-extraction-district-name(district: $district) }.
