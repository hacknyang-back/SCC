        if (root == "writes")
        {
            foreach (int delay in new[] { 0, 250 })
            for (int j = 0; j <= 5; j++)
            {
                var p = LectureSession.Create(NewFolder(), "write");
                var c = Busy(20);
                SceneSerializer.TestDelay = delay;
                long begin = Stopwatch.GetTimestamp();
                p.Add(c);
                p.SaveScene(c);
                double returned = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                // wait here
                double complete = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                var check = LectureSession.Open(p.Folder);
                if (c.Dirty || check.Scenes.Count != 1 || check.Scenes[0].Id != c.Id || check.Scenes[0].State.Objects.Count != 20)
                    throw new IOException("missing scene");
                if (j > 0) Console.WriteLine(FormattableString.Invariant($"{version},{round},{j},{delay},{returned:F4},{complete:F4}"));
            }
            return;
        }
