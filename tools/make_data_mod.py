#!/usr/bin/env python3
"""Writes DustlifeMeitou.mod, the data file Meitou lists the mod folder by. Author: PZA. GPLv3 or later.

FCS mod file, type 16. One record since 0.9.0: the stolen war orders the Shinobi Thieves sell, a MAP_ITEM without towns in no vendor list
(Game/EngineOrders.cs puts it on the shelves and reads it). Its looks are the game's own map item.

  python -I tools/make_data_mod.py <output file>
"""
import struct
import sys


def i32(v): return struct.pack("<i", v)
def text(s): b = s.encode("utf-8"); return i32(len(b)) + b
def table(d, value): return i32(len(d)) + b"".join(text(k) + value(v) for k, v in d.items())


def data_mod():
    out = i32(16) + i32(2) + text("PZA")
    out += text("Dustlife for Meitou (code mod pza.dustlife): the factions' war goes on off screen. Holds one item, the stolen war orders. GPLv3.")
    out += text("gamedata.base,rebirth.mod") + text("")
    out += i32(2) + i32(1)                                 # next id, records
    out += i32(0) + i32(102) + i32(1)                      # record: size (unread), type MAP_ITEM, id
    out += text("Stolen War Orders") + text("1-DustlifeMeitou.mod")
    out += struct.pack("<I", 0x10)                         # a new record, saved once
    out += table({"artifact": 0, "auto icon image": 0, "has collision": 1, "trade item": 0}, lambda v: struct.pack("<B", v))
    out += table({"charges": 1, "icon offset H": 0, "icon offset pitch": 90, "icon offset roll": 0, "icon offset V": 0, "icon offset yaw": 90,
                  "icon zoom": 2, "profitability": 0.2, "quality": 1, "weight kg": 0}, lambda v: struct.pack("<f", v))
    out += table({"inventory footprint height": 2, "inventory footprint width": 2, "inventory sound": 2, "stackable": 1, "unlock count": 1,
                  "value": 4000}, i32)
    out += i32(0) + i32(0)                                 # vec3, vec4
    out += table({"description": "Marching orders with the seal cut off: which town, how many men, and the day. Somebody will be hanged for "
                                 "losing these. Pick them up and the attack is marked on your World Map (the paper is used up)."}, text)
    out += table({"ground mesh": "", "icon": ".\\data\\items\\icons\\mapitem2.png", "mesh": ".\\data\\items\\meshes\\Item_Map.mesh",
                  "physics file": ".\\data\\items\\meshes\\Item_Generic.xml"}, text)
    out += i32(1) + text("material") + i32(1) + text("45548-changes_otto.mod") + i32(0) * 3
    return out + i32(0)                                    # instances


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    with open(sys.argv[1], "wb") as f:
        f.write(data_mod())
