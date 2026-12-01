import React, { useMemo } from "react";
import qrcode from "qrcode-generator";

// qr code drawn locally as svg: the otpauth uri carries the 2fa secret, it must never go to a qr web service.
// always dark on white with a quiet zone, phone scanners struggle with inverted codes in dark mode
export default function QrCode({ value, size = 184, label }) {
	const { n, d } = useMemo(() => {
		const qr = qrcode(0, "M");
		qr.addData(value);
		qr.make();
		const count = qr.getModuleCount();
		let path = "";
		for (let r = 0; r < count; r++)
			for (let c = 0; c < count; c++)
				if (qr.isDark(r, c)) path += "M" + (c + 4) + " " + (r + 4) + "h1v1h-1z";
		return { n: count + 8, d: path };
	}, [value]);
	return (
		<svg className="qr-code" width={size} height={size} viewBox={"0 0 " + n + " " + n} shapeRendering="crispEdges" role="img" aria-label={label}>
			<rect width={n} height={n} fill="#fff" />
			<path d={d} fill="#000" />
		</svg>
	);
}
