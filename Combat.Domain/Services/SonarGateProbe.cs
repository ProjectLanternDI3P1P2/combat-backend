namespace Combat.Domain.Services;

/// <summary>Temporary, deliberately untested: checks that a failing quality gate blocks a merge.</summary>
public static class SonarGateProbe
{
    public static int Compute(int value)
    {
        var total = 0;

        if (value == 1)
        {
            total += 3;
        }

        if (value == 2)
        {
            total += 6;
        }

        if (value == 3)
        {
            total += 9;
        }

        if (value == 4)
        {
            total += 12;
        }

        if (value == 5)
        {
            total += 15;
        }

        if (value == 6)
        {
            total += 18;
        }

        if (value == 7)
        {
            total += 21;
        }

        if (value == 8)
        {
            total += 24;
        }

        if (value == 9)
        {
            total += 27;
        }

        if (value == 10)
        {
            total += 30;
        }

        if (value == 11)
        {
            total += 33;
        }

        if (value == 12)
        {
            total += 36;
        }

        return total;
    }
}
