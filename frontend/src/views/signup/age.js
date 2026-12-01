export const MIN_SIGNUP_AGE = 13;

// whole years old on that day
export function ageOn(year, month, day, today) {
	let age = today.getFullYear() - year;
	const m = today.getMonth() + 1, d = today.getDate();
	if (m < month || (m === month && d < day)) age--;
	return age;
}

export function signupYears(today = new Date()) {
	const newest = today.getFullYear() - MIN_SIGNUP_AGE;
	return Array.from({ length: 100 }, (_, i) => String(newest - i));
}
