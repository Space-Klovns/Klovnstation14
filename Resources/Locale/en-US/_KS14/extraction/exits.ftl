ks-extraction-toll-insufficient = TOLL GATE: { $price } SCRIP REQUIRED. YOU HAVE { $balance }.
ks-extraction-toll-not-contractor = TOLL GATE: CONTRACTORS' SCRIP ONLY.
ks-extraction-toll-closed = TOLL GATE: TILL SHUT. NO LEDGER.
ks-extraction-toll-accepted = The toll gate takes { $price } scrip.
ks-extraction-toll-examine = A screen reads: TOLL { $price } SCRIP.

ks-extraction-crate-pad-empty = CARGO PAD: CRADLE EMPTY. LOAD A MANIFEST CRATE.
ks-extraction-crate-pad-unstamped = CARGO PAD: CRATE NOT ON THE FACILITY MANIFEST.
ks-extraction-crate-pad-stale = CARGO PAD: CRATE IS FROM AN EARLIER MANIFEST.
ks-extraction-crate-pad-spent = CARGO PAD: CRATE ALREADY DELIVERED.
ks-extraction-crate-pad-delivered = The cargo pad logs the crate to you: { $score } points.
ks-extraction-crate-pad-dead = The cargo pad is shut. The raid it served is over.
ks-extraction-crate-pad-charging = The cargo pad calls a pod down for { THE($user) }.
ks-extraction-crate-pad-examine = { $live ->
    [true] The pad's cradle takes one manifest crate. A pod carries it up with whoever loads it.
   *[false] The cargo pad is shut.
}
ks-extraction-crate-pad-slot = cradle
ks-extraction-condition-toll = Toll
ks-extraction-condition-power = Needs power
ks-extraction-condition-crate = Needs crate
