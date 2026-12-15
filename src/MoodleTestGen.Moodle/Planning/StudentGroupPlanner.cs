using System.Globalization;

namespace MoodleTestGen.Moodle;

/// <summary>Decides where the course group of each target comes from: the course itself, or a cohort.</summary>
internal static class StudentGroupPlanner
{
    /// <summary>The targets without a course group, which preflight looks up among the cohorts.</summary>
    public static IReadOnlyList<MoodleGroupName> MissingGroups(
        IReadOnlyList<MoodleQuizTarget> targets,
        IReadOnlyList<ExistingGroup> groups)
    {
        return targets
            .Select(target => target.Group)
            .Where(name => !groups.Any(group => name.Matches(group.Name)))
            .Distinct()
            .ToArray();
    }

    public static PlannedGroup Plan(
        MoodleGroupName name,
        bool enrolStudents,
        StudentGroupsSnapshot snapshot,
        List<ApplyBlocker> blockers)
    {
        PlannedGroup Block(ApplyBlockerKind kind, string message)
        {
            var blocker = new ApplyBlocker(Kind: kind, Message: message);
            if (!blockers.Contains(blocker))
            {
                blockers.Add(blocker);
            }
            return PlannedGroup.Unresolved(name);
        }

        var groups = snapshot.Groups
            .Where(group => name.Matches(group.Name))
            .ToArray();
        if (groups.Length > 1)
        {
            return Block(
                ApplyBlockerKind.AmbiguousGroup,
                $"The course has {groups.Length} groups named '{name.Value}'.");
        }
        if (groups.Length == 1)
        {
            if (groups[0].MemberCount == 0)
            {
                return Block(
                    ApplyBlockerKind.EmptyGroup,
                    $"Course group '{name.Value}' has no members. Add its students, or delete it to have it created from the cohort.");
            }
            return PlannedGroup.Existing(name, groups[0]);
        }

        var cohorts = snapshot.Cohorts
            .Where(candidate => candidate.Matches(name))
            .ToArray();
        if (cohorts.Length == 0)
        {
            return Block(
                ApplyBlockerKind.GroupNotFound,
                $"The course has no group '{name.Value}', and no visible cohort has that name or idnumber.");
        }
        if (cohorts.Length > 1)
        {
            var cohortIds = cohorts.Select(match => match.Id.Value.ToString(CultureInfo.InvariantCulture));
            var ids = string.Join(separator: ", ", values: cohortIds);
            return Block(
                ApplyBlockerKind.AmbiguousGroup,
                $"Multiple cohorts match '{name.Value}' (ids {ids}). Create the course group by hand.");
        }
        var cohort = cohorts[0];
        if (enrolStudents)
        {
            if (snapshot.Enrolment is null)
            {
                return Block(
                    ApplyBlockerKind.EnrolmentUnavailable,
                    "Students cannot be enrolled: the course needs manual enrolment with a default role, and the permission to use it.");
            }
        }
        else if (!cohort.HasEnrolledMembers)
        {
            return Block(
                ApplyBlockerKind.EmptyGroup,
                $"Nobody in cohort '{cohort.Name}' is enrolled in the course. Enrol them, or allow it with --enrol-students.");
        }
        return PlannedGroup.FromCohort(name, cohort);
    }
}
