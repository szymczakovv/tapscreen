#!/usr/bin/env python3
"""BQCC touch: move gamadril's Goodix node from TWI1 (GT968) to TWI3 (GT911).

Idempotent. Address 0x5D, INT PG07, RST PG08 come from the stock BQCC sys_config [ctp_para] (PANEL.md).
SCK/SDA = PG10/PG11 is NOT from the BQCC notes: it is what the sibling W022 board (same F133/Melis
platform) uses, and the base DTS default (PG07/PG06) cannot be right because PG07 is the interrupt.
Coordinates are left native (portrait, like the panel); LVGL scales and rotates them.
The gt9xxnew driver is built with GTP_DRIVER_SEND_CFG=0: it never writes the controller's config.
Usage: patch_touch_dts.py path/to/board.dts
"""
import re
import sys

path = sys.argv[1]
dts = open(path, newline="").read()

NODE = """	ctp@5d {
		compatible = "allwinner,goodix";
		device_type = "ctp";
		reg = <0x5d>;
		status = "okay";
		ctp_name = "gt9xxnew_ts";
		ctp_twi_id = <0x3>;
		ctp_twi_addr = <0x5d>;
		ctp_screen_max_x = <480>;
		ctp_screen_max_y = <1280>;
		ctp_revert_x_flag = <0x0>;
		ctp_revert_y_flag = <0x0>;
		ctp_exchange_x_y_flag = <0x0>;
		ctp_int_port = <&pio PG 7 GPIO_ACTIVE_HIGH>;
		ctp_wakeup = <&pio PG 8 GPIO_ACTIVE_HIGH>;
	};
"""


def block(name):
    m = re.search(rf"^&{name} \{{.*?^\}};\n", dts, flags=re.S | re.M)
    assert m, f"no &{name} block found"
    return m


# 1. TWI3 pins.
for label in ("twi3_pins_a", "twi3_pins_b"):
    dts, n = re.subn(rf"({label}: [^\n]*\{{\n\s*pins = )[^;]*;", r'\1"PG10", "PG11";', dts, count=1)
    assert n == 1, f"no {label} found"

# 2. Remove the GT968 node from TWI1.
m = block("twi1")
twi1 = re.sub(r"\n\tctp@5d \{.*?\n\t\};\n", "\n", m.group(0), flags=re.S)
assert "ctp@5d" not in twi1
dts = dts[:m.start()] + twi1 + dts[m.end():]

# 3. Enable TWI3 with the GT911 as its only device (the rda5807 radio there is an SDK sample).
m = block("twi3")
head = re.split(r"\n\s*\n|\n\t[\w-]+@", m.group(0), maxsplit=1)[0].rstrip()
head = re.sub(r'status\s*=\s*"\w+";', 'status = "okay";', head)
assert 'status = "okay";' in head and "twi3_pins_a" in head
dts = dts[:m.start()] + head + "\n\n" + NODE + "};\n" + dts[m.end():]

assert dts.count("ctp@5d {") == 1 and dts.count("{") == dts.count("}")
open(path, "w", newline="").write(dts)
print("touch: GT911 0x5d on TWI3 (PG10/PG11), INT PG07, RST PG08")
