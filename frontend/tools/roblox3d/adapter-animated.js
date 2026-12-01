Roblox.AnimatedThumbnails = (function () {
	var near = .1, far = 1e3;

	function load(span, m, done, fail) {
		var holder = span.parentNode || span;
		var dead = false, raf = 0, timer = 0, controls, frame = 0, loops = 0;
		function w() { return holder.clientWidth; }
		function h() { return holder.clientHeight; }

		var renderer = new THREE.WebGLRenderer({ antialias: !0, alpha: !0 });
		var dist = new THREE.Vector3(m.aabb.max.x, m.aabb.max.y, m.aabb.max.z).length() * 4;
		var fov = typeof m.camera.fov != "undefined" ? m.camera.fov : 70;
		var camera = new THREE.PerspectiveCamera(fov, w() / h(), near, Math.max(dist, far));
		var scene = new THREE.Scene();
		scene.add(camera);

		var names = Object.keys(m.partobjs), parts = {}, loaded = 0;

		function render() { renderer.render(scene, camera); }
		function step() {
			controls.update();
			if (frame === m.frames.length) { frame = 0; loops++; }
			var f = m.frames[frame];
			for (var i = 0; i < names.length; i++) {
				var p = f[names[i]], o = parts[names[i]];
				if (p === undefined || o === undefined) continue;
				o.children[1].position.set(p.Position.x, p.Position.y, p.Position.z);
				o.children[1].quaternion.set(p.Rotation.x, p.Rotation.y, p.Rotation.z, p.Rotation.w);
				o.updateMatrix();
			}
			frame++;
		}
		function tick() {
			if (dead) return;
			step();
			controls.enabled && controls.update();
			TWEEN.update();
			render();
			raf = requestAnimationFrame(tick);
		}
		function resize() {
			camera.aspect = w() / h();
			camera.updateProjectionMatrix();
			renderer.setSize(w(), h());
		}
		function onResize() { clearTimeout(timer); timer = setTimeout(resize, 100); }
		function start() {
			Roblox.ThumbnailUtils.addLightsToScene(scene, camera);
			scene.add(camera);
			renderer.setSize(w(), h());
			window.addEventListener("resize", onResize);
			controls = new THREE.OrbitControls(camera, span, m, "animated");
			controls.addEventListener("change", render);
			render();
			tick();
			done && done(renderer.domElement);
		}
		function onPart(name, obj, mats) {
			if (dead) return;
			mats.preload();
			var mesh = obj.children[1];
			mesh.geometry.computeBoundingBox();
			var bb = mesh.geometry.boundingBox, c = new THREE.Vector3();
			c.subVectors(bb.max, bb.min).multiplyScalar(.5).add(bb.min);
			c.applyMatrix4(obj.children[0].matrixWorld);
			mesh.geometry.applyMatrix(new THREE.Matrix4().makeTranslation(-c.x, -c.y, -c.z));
			mesh.geometry.verticesNeedUpdate = !0;
			mesh.position.set(c.x, c.y, c.z);
			parts[name] = obj;
			obj.matrixAutoUpdate = !1;
			scene.add(obj);
			if (++loaded === names.length) start();
		}

		var loader = new THREE.OBJMTLLoader();
		names.forEach(function (name) {
			var files = m.partobjs[name].files;
			loader.load(files["scene.obj"].content, files["scene.mtl"].content, function (obj, mats) { onPart(name, obj, mats); });
		});

		return {
			loops: function () { return loops; },
			dispose: function () {
				dead = true;
				cancelAnimationFrame(raf);
				clearTimeout(timer);
				window.removeEventListener("resize", onResize);
				TWEEN.removeAll();
				renderer.dispose();
				renderer.forceContextLoss && renderer.forceContextLoss();
			}
		};
	}

	return { load: load };
})();
