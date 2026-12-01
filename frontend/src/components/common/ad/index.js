import React, { useEffect, useState } from "react";

const bodyTheme = () => (document.body.classList.contains("dark-theme") ? "dark" : "light");

const slots = {
	1: { width: 728, height: 110 },
	2: { width: 160, height: 612 },
	3: { width: 300, height: 253 }
};

export default function Ad({ slot, title, name, adSlot, width, height }) {
	const s = slots[slot] || slots[1]; // slot size
	const label = title || name || ("Roblox_Ad_" + slot);
	const [theme, setTheme] = useState(bodyTheme);
	useEffect(() => {
		const mo = new MutationObserver(() => setTheme(bodyTheme()));
		mo.observe(document.body, { attributes: true, attributeFilter: ["class"] });
		return () => mo.disconnect();
	}, []);

	return (
		<iframe
			title={label}
			name={name}
			allowTransparency="true"
			frameBorder="0"
			height={String(height || s.height)}
			scrolling="no"
			src={"/user-sponsorship/" + (slot || 1) + "?theme=" + theme}
			width={String(width || s.width)}
			data-js-adtype="iframead"
			data-ad-slot={adSlot}
		/>
	);
}
