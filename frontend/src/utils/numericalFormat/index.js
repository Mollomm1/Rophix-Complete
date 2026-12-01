function formatFull(value) {
    const number = Number(value);

    if (!Number.isFinite(number)) {
        return "0";
    }

    return Math.trunc(number).toLocaleString("en-US");
}

function formatKMBT(value) {
    const number = Number(value);

    if (!Number.isFinite(number)) {
        return "0";
    }

    const abs = Math.abs(number);
    const sign = number < 0 ? "-" : "";

    if (abs < 10000) {
        return `${sign}${Math.floor(abs).toLocaleString("en-US")}`;
    }

    const units = [
        { value: 1e12, suffix: "T" },
        { value: 1e9, suffix: "B" },
        { value: 1e6, suffix: "M" },
        { value: 1e3, suffix: "K" }
    ];

    for (const unit of units) {
        if (abs >= unit.value) {
            const scaled = abs / unit.value;
            const digits = Math.floor(scaled);

            const formatted =
                digits >= 100
                    ? digits.toString()
                    : scaled.toFixed(1).replace(/\.0$/, "");

            return `${sign}${formatted}${unit.suffix}`;
        }
    }

    return `${sign}${Math.floor(abs)}`;
}

const numericalFormat = {
    formatKMBT,
    formatFull
};

export default numericalFormat;